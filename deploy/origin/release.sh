#!/usr/bin/env bash
set -euo pipefail

: "${RENDER_API_KEY:?Set the Render API key}"
: "${RENDER_SERVICE_ID:?Set the Render service ID}"
: "${RELEASE_COMMIT:?Set the tested Git commit}"
: "${CEMS_ORIGIN_URL:?Set the origin URL}"

api="https://api.render.com/v1/services/$RENDER_SERVICE_ID/deploys"
header="Authorization: Bearer $RENDER_API_KEY"
payload="$(jq -cn --arg commit "$RELEASE_COMMIT" '{commitId: $commit}')"
deploy="$(curl -fsS -H "$header" -H 'Content-Type: application/json' -d "$payload" "$api")"
id="$(jq -er '.id' <<< "$deploy")"

for attempt in {1..90}; do
    status="$(curl -fsS --retry 2 -H "$header" "$api/$id" | jq -er '.status')"
    case "$status" in
        live)
            test "$(curl -fsS --retry 5 --retry-all-errors "${CEMS_ORIGIN_URL%/}/healthz")" = ok
            exit 0
            ;;
        *_failed|canceled|deactivated)
            echo "Render release finished with status $status." >&2
            exit 1
            ;;
    esac
    echo "Render release status $status."
    sleep 10
done
echo "Render did not report a live release in time." >&2
exit 1
