#!/usr/bin/env bash
set -euo pipefail
set +x

if [[ -z "${AZP_URL:-}" ]]; then
    printf '%s\n' 'An Azure DevOps organization URL is required.' >&2
    exit 1
fi

unset -v TOKEN
unset -v TOKEN_FILE
TOKEN=
TOKEN_FILE=
if [[ -n "${AZP_TOKEN:-}" ]]; then
    TOKEN="${AZP_TOKEN}"
elif [[ -n "${AZP_TOKEN_FILE:-}" && -r "${AZP_TOKEN_FILE}" ]]; then
    TOKEN_FILE="${AZP_TOKEN_FILE}"
    TOKEN="$(<"$TOKEN_FILE")"
else
    printf '%s\n' 'An Agent Pools PAT is required.' >&2
    exit 1
fi

export VSO_AGENT_IGNORE="AZP_TOKEN,AZP_TOKEN_FILE"
unset AZP_TOKEN
unset AZP_TOKEN_FILE

if [[ -z "$TOKEN" ]]; then
    printf '%s\n' 'The Agent Pools PAT is empty.' >&2
    exit 1
fi

export AZP_POOL="${AZP_POOL:-AZ400-SelfHosted-Sandbox}"
export OS_CARRIER="${OS_CARRIER:-WSLC}"
export AZ400_SANDBOX=true

if [[ -S /var/run/docker.sock && -r /var/run/docker.sock && -w /var/run/docker.sock ]]; then
    export DOCKER_DAEMON=true
else
    unset DOCKER_DAEMON
fi

cd /azp

RUN_PID=
CONFIGURED=false

cleanup() {
    trap - EXIT INT TERM
    if [[ -n "$RUN_PID" ]] && kill -0 "$RUN_PID" 2>/dev/null; then
        kill -TERM "$RUN_PID" 2>/dev/null || true
        wait "$RUN_PID" 2>/dev/null || true
    fi
    if [[ "$CONFIGURED" == true || -f .agent ]]; then
        ./config.sh remove --unattended --auth pat --token "$TOKEN" >/dev/null 2>&1 || true
    fi
}

trap cleanup EXIT INT TERM

./config.sh --unattended \
    --url "$AZP_URL" \
    --auth pat \
    --token "$TOKEN" \
    --pool "$AZP_POOL" \
    --agent "${AZP_AGENT_NAME:-az400-${OS_CARRIER,,}-$(hostname)}" \
    --replace \
    --work _work
CONFIGURED=true

./run.sh &
RUN_PID=$!
wait "$RUN_PID"
