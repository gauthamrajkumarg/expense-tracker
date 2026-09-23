"""Validate repository-scoped Codex agent configuration invariants."""

from __future__ import annotations

import sys
import tomllib
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
EXPECTED_INSTRUCTIONS = (
    Path("AGENTS.md"),
    Path("backend/AGENTS.md"),
    Path("frontend/AGENTS.md"),
    Path("deploy/AGENTS.md"),
)
EXPECTED_AGENTS = {
    "backend_developer": Path(".codex/agents/backend-developer.toml"),
    "frontend_developer": Path(".codex/agents/frontend-developer.toml"),
    "test_engineer": Path(".codex/agents/test-engineer.toml"),
    "documentation_writer": Path(".codex/agents/documentation-writer.toml"),
    "backlog_maintainer": Path(".codex/agents/backlog-maintainer.toml"),
    "pull_request_reviewer": Path(".codex/agents/pull-request-reviewer.toml"),
    "platform_engineer": Path(".codex/agents/platform-engineer.toml"),
}
READ_ONLY_AGENTS = {"backlog_maintainer", "pull_request_reviewer"}


def load_toml(path: Path) -> dict:
    with path.open("rb") as handle:
        return tomllib.load(handle)


def validate() -> list[str]:
    errors: list[str] = []

    for relative_path in EXPECTED_INSTRUCTIONS:
        if not (ROOT / relative_path).is_file():
            errors.append(f"missing instruction file: {relative_path.as_posix()}")

    config_path = ROOT / ".codex/config.toml"
    if not config_path.is_file():
        errors.append("missing Codex config: .codex/config.toml")
        return errors

    try:
        config = load_toml(config_path)
    except (OSError, tomllib.TOMLDecodeError) as error:
        errors.append(f"invalid Codex config: {error}")
        return errors

    agents = config.get("agents", {})
    if agents.get("max_concurrent_threads_per_session") != 3:
        errors.append("agents.max_concurrent_threads_per_session must equal 3")

    registrations = {key: value for key, value in agents.items() if isinstance(value, dict)}
    if set(registrations) != set(EXPECTED_AGENTS):
        errors.append(
            "registered agents must be exactly: " + ", ".join(sorted(EXPECTED_AGENTS))
        )

    names: set[str] = set()
    descriptions: set[str] = set()
    for role, relative_path in EXPECTED_AGENTS.items():
        registration = registrations.get(role, {})
        expected_config_file = f"./agents/{relative_path.name}"
        if registration.get("config_file") != expected_config_file:
            errors.append(f"{role} must register {expected_config_file}")

        agent_path = ROOT / relative_path
        if not agent_path.is_file():
            errors.append(f"missing agent definition: {relative_path.as_posix()}")
            continue

        try:
            agent = load_toml(agent_path)
        except (OSError, tomllib.TOMLDecodeError) as error:
            errors.append(f"invalid agent definition {relative_path.as_posix()}: {error}")
            continue

        name = agent.get("name")
        description = agent.get("description")
        instructions = agent.get("developer_instructions")
        if not isinstance(name, str) or not name.strip():
            errors.append(f"{relative_path.as_posix()} needs a non-empty name")
        elif name != role:
            errors.append(
                f"{relative_path.as_posix()} name must equal registered role {role!r}"
            )
        elif name in names:
            errors.append(f"duplicate agent name: {name}")
        else:
            names.add(name)

        if not isinstance(description, str) or not description.strip():
            errors.append(f"{relative_path.as_posix()} needs a non-empty description")
        elif description in descriptions:
            errors.append(f"duplicate agent description: {description}")
        else:
            descriptions.add(description)

        if not isinstance(instructions, str) or not instructions.strip():
            errors.append(f"{relative_path.as_posix()} needs developer_instructions")

        if role in READ_ONLY_AGENTS:
            if agent.get("sandbox_mode") != "read-only":
                errors.append(f"{role} must set sandbox_mode = read-only")
            normalized = instructions.lower() if isinstance(instructions, str) else ""
            if "explicit" not in normalized or "authorization" not in normalized:
                errors.append(
                    f"{role} must require explicit orchestration or user authorization"
                )
            if "github state" not in normalized:
                errors.append(f"{role} must explicitly protect GitHub state")
            owner_only_terms = ("approval", "auto-merge", "merging", "never permitted", "repository owner")
            missing_owner_only_terms = [
                term for term in owner_only_terms if term not in normalized
            ]
            if missing_owner_only_terms:
                errors.append(
                    f"{role} must unconditionally reserve approval, auto-merge, and merging "
                    "for the repository owner; missing terms: "
                    + ", ".join(missing_owner_only_terms)
                )

    return errors


if __name__ == "__main__":
    failures = validate()
    if failures:
        print("Agent configuration validation FAILED:")
        for failure in failures:
            print(f"- {failure}")
        sys.exit(1)
    print("Agent configuration validation passed: 4 instruction files, 7 agents, concurrency 3.")
