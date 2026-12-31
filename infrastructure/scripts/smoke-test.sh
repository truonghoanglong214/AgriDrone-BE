#!/usr/bin/env bash
# ==============================================================================
# AgriDrone — Production Post-Deployment Smoke Test Script
# Usage: ./smoke-test.sh [api_domain]
# ==============================================================================

set -euo pipefail

BASE_DIR="/opt/agridrone"
ENV_FILE="${BASE_DIR}/secrets/.env.production"

read_env_value() {
    local key="$1"
    grep "^${key}=" "${ENV_FILE}" 2>/dev/null | head -n 1 | cut -d '=' -f2- | tr -d '\r'
}

API_DOMAIN_RESOLVED="${1:-$(read_env_value API_DOMAIN || true)}"
if [ -z "${API_DOMAIN_RESOLVED}" ]; then
    API_DOMAIN_RESOLVED="$(read_env_value APP_DOMAIN || true)"
fi
API_DOMAIN_RESOLVED="${API_DOMAIN_RESOLVED:-localhost}"
API_BASE="https://${API_DOMAIN_RESOLVED}"

echo "========================================================================"
echo "Starting AgriDrone Smoke Test for domain: ${API_DOMAIN_RESOLVED}"
echo "========================================================================"

FAILED=0

check_endpoint() {
    local name="$1"
    local url="$2"
    local expected_status="$3"
    local attempts=8
    local delay=3

    echo -n "Checking ${name} (${url})... "
    HTTP_CODE="000"
    for ((i=1; i<=attempts; i++)); do
        HTTP_CODE=$(curl -sk -o /dev/null -w "%{http_code}" --connect-timeout 10 --max-time 15 "${url}" 2>/dev/null || true)
        HTTP_CODE="${HTTP_CODE:-000}"
        if [ "${HTTP_CODE}" = "${expected_status}" ]; then
            break
        fi
        sleep "${delay}"
    done

    if [ "${HTTP_CODE}" = "${expected_status}" ]; then
        echo "PASS (HTTP ${HTTP_CODE})"
    else
        echo "FAIL (Expected ${expected_status}, got ${HTTP_CODE})"
        FAILED=$((FAILED + 1))
    fi
}

# 1. Container health checks (scoped to agridrone-production project)
echo "===> [1/4] Checking Docker Container Health..."
cd "${BASE_DIR}"
UNHEALTHY=$(docker ps --filter "label=com.docker.compose.project=agridrone-production" --filter "health=unhealthy" -q 2>/dev/null | wc -l | tr -d ' ' || echo 0)
if [ "${UNHEALTHY}" -gt 0 ]; then
    echo "ERROR: Found ${UNHEALTHY} unhealthy container(s) in agridrone-production!"
    docker compose --env-file "${ENV_FILE}" -f compose.production.yaml ps
    FAILED=$((FAILED + 1))
else
    echo "All active agridrone-production compose services are healthy/running."
fi

# 2. Public Endpoints via Caddy (HTTPS)
echo "===> [2/4] Testing API Health Endpoints..."
check_endpoint "API Liveness" "${API_BASE}/health/live" "200"
check_endpoint "API Readiness" "${API_BASE}/health/ready" "200"
check_endpoint "MinIO Storage Health" "${API_BASE}/health/minio" "200"

# 3. Security: Check that internal data ports are not published on host
echo "===> [3/4] Verifying Host Port Isolation..."
if command -v ss >/dev/null 2>&1; then
    LISTEN_SOCKETS="$(ss -tlnH 2>/dev/null || true)"
    for PORT in 5432 5672 15672 6379 9001 8000 3000; do
        if echo "${LISTEN_SOCKETS}" | awk '{print $4}' | grep -qE "(^|:)${PORT}$"; then
            echo "WARNING: Port ${PORT} is listening on host! Verify firewall/compose exposure."
        else
            echo "Port ${PORT} is NOT listening on host. (Secure)"
        fi
    done
else
    echo "Skipping host port check ('ss' command unavailable)."
fi

# 4. Safety flags check
echo "===> [4/4] Verifying Business Safety Flags..."
# Set SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED=true in /opt/agridrone/secrets/.env.production
# only when SurveyPayments__Enabled=true is intentionally enabled for demo/production.
if ! PAYMENT_FLAGS=$(docker compose --env-file "${ENV_FILE}" -f compose.production.yaml exec -T api sh -c '
    printf "%s:%s\n" "${SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED-false}" "${SurveyPayments__Enabled-false}"
'); then
    echo "CRITICAL ERROR: Could not read SurveyPayments settings from the API container."
    FAILED=$((FAILED + 1))
else
    PAYMENT_FLAGS="${PAYMENT_FLAGS//$'\r'/}"
    EXPECTED_PAYMENTS="${PAYMENT_FLAGS%%:*}"
    ACTUAL_PAYMENTS="${PAYMENT_FLAGS#*:}"
    EXPECTED_PAYMENTS="${EXPECTED_PAYMENTS,,}"
    ACTUAL_PAYMENTS="${ACTUAL_PAYMENTS,,}"

    case "${EXPECTED_PAYMENTS}:${ACTUAL_PAYMENTS}" in
        false:false|true:true)
            echo "Safety Gate: SurveyPayments is ${ACTUAL_PAYMENTS}, matching deployment expectation. OK."
            ;;
        false:true|true:false)
            echo "CRITICAL ERROR: SurveyPayments__Enabled is ${ACTUAL_PAYMENTS}, expected ${EXPECTED_PAYMENTS}."
            echo "Hint: Ensure SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED matches SurveyPayments__Enabled in ${ENV_FILE}."
            FAILED=$((FAILED + 1))
            ;;
        *)
            echo "CRITICAL ERROR: SurveyPayments__Enabled and SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED must resolve to true or false."
            FAILED=$((FAILED + 1))
            ;;
    esac
fi

echo "========================================================================"
if [ "${FAILED}" -eq 0 ]; then
    echo "SMOKE TEST RESULT: ALL CHECKS PASSED!"
    exit 0
else
    echo "SMOKE TEST RESULT: ${FAILED} CHECK(S) FAILED!"
    exit 1
fi
