"""End-to-end checks for backend configuration loading and validation."""

from __future__ import annotations

import os
from pathlib import Path
import subprocess
import sys
import tempfile
from typing import Sequence

SCRIPT_DIRECTORY = Path(__file__).resolve().parent
BACKEND_DIRECTORY = SCRIPT_DIRECTORY.parent
API_DIRECTORY = BACKEND_DIRECTORY / "src" / "ExpenseTracker.Api"
LOCAL_CONFIG = API_DIRECTORY / "appsettings.Local.json"
API_DLL = API_DIRECTORY / "bin" / "Release" / "net10.0" / "ExpenseTracker.Api.dll"
REQUIRED_ERRORS = (
    "MongoDb:ConnectionString is required.",
    "MongoDb:DatabaseName is required.",
)
MONGODB_ENVIRONMENT_KEYS = {
    "mongodb__connectionstring",
    "mongodb__databasename",
}


def run_api(
    *,
    environment_overrides: dict[str, str] | None = None,
    arguments: Sequence[str] = (),
) -> tuple[bool, str]:
    environment = {
        key: value
        for key, value in os.environ.items()
        if key.lower() not in MONGODB_ENVIRONMENT_KEYS
    }
    environment.update(
        {
            "ASPNETCORE_ENVIRONMENT": "Production",
            "DOTNET_ENVIRONMENT": "Production",
            "ASPNETCORE_URLS": "http://127.0.0.1:0",
            # These checks isolate Mongo configuration precedence, not provider
            # connectivity. Supply validated, deliberately non-live auth inputs.
            "Authentication__Issuer": "https://identity.example.invalid/realms/expense-tracker",
            "Authentication__MetadataAddress": "https://identity.example.invalid/realms/expense-tracker/.well-known/openid-configuration",
            "Authentication__Audience": "expense-tracker-api",
            "KeycloakAdmin__BaseUrl": "https://identity.example.invalid",
            "KeycloakAdmin__Realm": "expense-tracker",
            "KeycloakAdmin__ClientId": "expense-tracker-session-admin",
            "KeycloakAdmin__ClientSecret": "synthetic-configuration-check-only",
            "ConnectionStrings__redis": "localhost:6379,password=synthetic-configuration-check-only,abortConnect=false",
            "Logging__EventLog__LogLevel__Default": "None",
            "Logging__EventLog__LogLevel__Microsoft": "None",
        }
    )
    if environment_overrides:
        environment.update(environment_overrides)

    # Invalid startup deliberately throws. Suppress Windows' inherited crash
    # dialog so an unattended check observes process exit, not a modal wait.
    old_error_mode = None
    if os.name == "nt":
        import ctypes
        old_error_mode = ctypes.windll.kernel32.SetErrorMode(0x0002)
    try:
        process = subprocess.Popen(
            ["dotnet", str(API_DLL), *arguments],
            cwd=API_DIRECTORY,
            env=environment,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
        )
    finally:
        if old_error_mode is not None:
            ctypes.windll.kernel32.SetErrorMode(old_error_mode)

    try:
        output, _ = process.communicate(timeout=15)
        return False, output
    except subprocess.TimeoutExpired:
        process.kill()
        output, _ = process.communicate()
        return True, output


def assert_invalid_configuration(
    scenario: str,
    *,
    environment_overrides: dict[str, str] | None = None,
    arguments: Sequence[str] = (),
) -> None:
    stayed_running, output = run_api(
        environment_overrides=environment_overrides,
        arguments=arguments,
    )
    if stayed_running or any(error not in output for error in REQUIRED_ERRORS):
        print(output)
        raise AssertionError(
            f"Expected key-specific startup validation errors for {scenario} configuration."
        )


def write_local_config(connection_string: str, database_name: str) -> None:
    LOCAL_CONFIG.write_text(
        (
            "{\n"
            '  "MongoDb": {\n'
            f'    "ConnectionString": "{connection_string}",\n'
            f'    "DatabaseName": "{database_name}"\n'
            "  }\n"
            "}\n"
        ),
        encoding="utf-8",
    )


def move_existing_config_aside() -> Path | None:
    if not os.path.lexists(LOCAL_CONFIG):
        return None

    descriptor, backup_name = tempfile.mkstemp(
        prefix=".appsettings.Local.",
        suffix=".backup",
        dir=API_DIRECTORY,
    )
    os.close(descriptor)
    backup_path = Path(backup_name)
    backup_path.unlink()
    LOCAL_CONFIG.replace(backup_path)
    return backup_path


def restore_existing_config(backup_path: Path | None) -> None:
    LOCAL_CONFIG.unlink(missing_ok=True)
    if backup_path is not None:
        backup_path.replace(LOCAL_CONFIG)


def main() -> None:
    if not API_DLL.exists():
        raise FileNotFoundError(
            f"{API_DLL} does not exist. Build the solution in Release mode first."
        )

    backup_path = move_existing_config_aside()

    try:
        assert_invalid_configuration("missing")

        write_local_config(" ", "")
        assert_invalid_configuration("blank")

        write_local_config(
            "mongodb://localhost:27017",
            "expense_tracker_configuration_test",
        )
        stayed_running, output = run_api()
        if not stayed_running or "Now listening on" not in output:
            print(output)
            raise AssertionError(
                "The API did not start with valid appsettings.Local.json values."
            )

        assert_invalid_configuration(
            "environment override",
            environment_overrides={
                "MongoDb__ConnectionString": " ",
                "MongoDb__DatabaseName": "",
            },
        )

        assert_invalid_configuration(
            "command-line override",
            environment_overrides={
                "MongoDb__ConnectionString": "mongodb://localhost:27017",
                "MongoDb__DatabaseName": "expense_tracker_environment_test",
            },
            arguments=(
                "--MongoDb:ConnectionString=",
                "--MongoDb:DatabaseName=",
            ),
        )
    finally:
        restore_existing_config(backup_path)

    print("Backend configuration startup checks passed.")


if __name__ == "__main__":
    try:
        main()
    except (AssertionError, FileNotFoundError) as error:
        print(error, file=sys.stderr)
        raise SystemExit(1) from error
