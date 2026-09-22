#!/usr/bin/env bash
set -euo pipefail

script_directory="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
backend_directory="$(cd -- "$script_directory/.." && pwd)"
api_directory="$backend_directory/src/ExpenseTracker.Api"
local_config="$api_directory/appsettings.Local.json"
output_file="$(mktemp)"

cleanup() {
  rm -f "$local_config" "$output_file"
}
trap cleanup EXIT

cat > "$local_config" <<'JSON'
{
  "MongoDb": {
    "ConnectionString": "mongodb://localhost:27017",
    "DatabaseName": "expense_tracker_configuration_test"
  }
}
JSON

set +e
ASPNETCORE_ENVIRONMENT=Production \
ASPNETCORE_URLS=http://127.0.0.1:5099 \
timeout 15s dotnet run \
  --project "$api_directory/ExpenseTracker.Api.csproj" \
  --configuration Release \
  --no-build \
  --no-launch-profile >"$output_file" 2>&1
status=$?
set -e

if [[ "$status" -ne 124 ]] || ! grep -q "Now listening on" "$output_file"; then
  cat "$output_file"
  echo "The API did not start with appsettings.Local.json." >&2
  exit 1
fi

echo "Local configuration startup check passed."
