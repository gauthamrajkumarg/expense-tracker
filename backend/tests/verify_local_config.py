"""End-to-end checks for backend configuration loading and validation."""

from __future__ import annotations

import os
from pathlib import Path
import subprocess
import sys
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


def run_api(
    *,
    environment_overrides: dict[str, str] | None = None,
    arguments: Sequence[str] = (),
) -> tuple[bool, str]:
    environment = os.environ.copy()
    environment.update(
        {
            "ASPNETCORE_ENVIRONMENT": "Production",
            "ASPNETCORE_URLS": "http://127.0.0.1:5099",
        }
    )
    if environment_overrides:
        environment.update(environment_overrides)

    process = subprocess.Popen(
        ["dotnet", str(API_DLL), *arguments],
        cwd=API_DIRECTORY,
        env=environment,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )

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


def main() -> None:
    if not API_DLL.exists():
        raise FileNotFoundError(
            f"{API_DLL} does not exist. Build the solution in Release mode first."
        )

    original_contents = LOCAL_CONFIG.read_bytes() if LOCAL_CONFIG.exists() else None

    try:
        LOCAL_CONFIG.unlink(missing_ok=True)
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
        if original_contents is None:
            LOCAL_CONFIG.unlink(missing_ok=True)
        else:
            LOCAL_CONFIG.write_bytes(original_contents)

    print("Backend configuration startup checks passed.")


if __name__ == "__main__":
    try:
        main()
    except (AssertionError, FileNotFoundError) as error:
        print(error, file=sys.stderr)
        raise SystemExit(1) from error
