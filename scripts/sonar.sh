#!/usr/bin/env bash

set -Eeuo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
readonly SCRIPT_DIR
REPO_ROOT="$(cd -- "${SCRIPT_DIR}/.." && pwd)"
readonly REPO_ROOT
readonly ENV_FILE="${REPO_ROOT}/.env"
readonly PROJECT_KEY="MicroService.Api"
readonly SOLUTION="MicroService.slnx"
readonly TEST_PROJECT="test/MicroService.Test/MicroService.Test.csproj"
readonly RESULTS_DIRECTORY=".test-results/sonar"

fail() {
    printf '[sonar] ERROR: %s\n' "$*" >&2
    exit 1
}

[[ -f "${ENV_FILE}" ]] || fail "Missing ${ENV_FILE}. Define SONAR_HOST_URL and SONAR_TOKEN."

while IFS='=' read -r env_key env_value; do
    env_value="${env_value%$'\r'}"
    case "${env_key}" in
        SONAR_HOST_URL|SONAR_TOKEN)
            if [[ "${env_value}" == \"*\" && "${env_value}" == *\" ]]; then
                env_value="${env_value:1:${#env_value}-2}"
            elif [[ "${env_value}" == \'*\' && "${env_value}" == *\' ]]; then
                env_value="${env_value:1:${#env_value}-2}"
            fi
            if [[ "${env_key}" == "SONAR_HOST_URL" ]]; then
                SONAR_HOST_URL="${env_value}"
                export SONAR_HOST_URL
            else
                SONAR_TOKEN="${env_value}"
                export SONAR_TOKEN
            fi
            ;;
    esac
done < "${ENV_FILE}"

: "${SONAR_HOST_URL:?SONAR_HOST_URL must be set in .env}"
: "${SONAR_TOKEN:?SONAR_TOKEN must be set in .env}"

export PATH="${HOME}/.dotnet:${HOME}/.dotnet/tools:${PATH}"
command -v dotnet >/dev/null 2>&1 || fail ".NET SDK not found. Run 'make setup'."
command -v dotnet-sonarscanner >/dev/null 2>&1 || fail "SonarScanner not found. Run 'make setup'."

cd "${REPO_ROOT}"

mkdir -p "${RESULTS_DIRECTORY}"
find "${RESULTS_DIRECTORY}" -mindepth 1 -delete

printf '[sonar] Starting analysis for %s\n' "${PROJECT_KEY}"
# Ignored on purpose: S6960 on SubwayController. Splitting it would move its endpoints to other
# controllers, changing the OpenAPI operation tags and the Swagger UI groups of /api/v1/Subway.
# (Analyzer rules reported as external_roslyn ignore these settings; they're set in .editorconfig.)
# Coverage covers the API's C# only: the Python scripts' tests run in `make test` and CI, but
# no Python coverage report is imported, so the scripts (and their tests) would count as uncovered.
dotnet-sonarscanner begin \
    "/k:${PROJECT_KEY}" \
    "/d:sonar.host.url=${SONAR_HOST_URL}" \
    "/d:sonar.token=${SONAR_TOKEN}" \
    "/d:sonar.exclusions=src/**/Program.cs,src/**/Extensions/**/*.cs" \
    "/d:sonar.coverage.exclusions=scripts/**" \
    "/d:sonar.issue.ignore.multicriteria=subwayController" \
    "/d:sonar.issue.ignore.multicriteria.subwayController.ruleKey=csharpsquid:S6960" \
    "/d:sonar.issue.ignore.multicriteria.subwayController.resourceKey=src/MicroService.WebApi/V1/Controllers/SubwayController.cs" \
    "/d:sonar.cs.vscoveragexml.reportsPaths=${RESULTS_DIRECTORY}/*.xml" \
    "/d:sonar.cs.vstest.reportsPaths=${RESULTS_DIRECTORY}/*.trx"

dotnet restore "${SOLUTION}"
dotnet build "${SOLUTION}" --configuration Release --no-restore
dotnet test --project "${TEST_PROJECT}" \
    --configuration Release \
    --no-build \
    --results-directory "${PWD}/${RESULTS_DIRECTORY}" \
    --report-xunit-trx \
    --coverage \
    --coverage-output-format xml

dotnet-sonarscanner end "/d:sonar.token=${SONAR_TOKEN}"
printf '[sonar] Analysis submitted successfully\n'
