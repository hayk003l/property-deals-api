#!/usr/bin/env bash
set -euo pipefail

IMAGE_TAG="${1:?Usage: send-deploy.sh <image-tag>}"
APP_TAG_VALUE="${APP_TAG_VALUE:-property-deals}"
DEPLOY_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REMOTE_DIR="/opt/property-deals"
TIMEOUT_SECONDS=900

if [[ ! "$IMAGE_TAG" =~ ^[A-Za-z0-9._-]{1,128}$ ]]; then
  echo "Invalid image tag: $IMAGE_TAG" >&2
  exit 1
fi

instance_ids="$(aws ec2 describe-instances \
  --filters "Name=tag:App,Values=$APP_TAG_VALUE" "Name=instance-state-name,Values=running" \
  --query 'Reservations[].Instances[].InstanceId' --output text)"
read -r -a instances <<< "$instance_ids"

if [[ ${#instances[@]} -eq 0 || "${instances[0]}" == "None" ]]; then
  echo "No running app server: the demo is off, so the images are pushed but not deployed."
  exit 0
fi

if [[ ${#instances[@]} -gt 1 ]]; then
  echo "Expected one app server but found ${#instances[@]}: ${instances[*]}" >&2
  exit 1
fi

instance_id="${instances[0]}"
bundle="$(tar -czf - -C "$DEPLOY_DIR" compose.prod.yml Caddyfile db-init.sql deploy.sh | base64 | tr -d '\r\n')"

parameters="$(cat <<JSON
{
  "commands": [
    "set -e",
    "mkdir -p $REMOTE_DIR",
    "echo $bundle | base64 -d | tar -xzf - --no-same-owner -C $REMOTE_DIR",
    "bash $REMOTE_DIR/deploy.sh $IMAGE_TAG"
  ],
  "executionTimeout": ["$TIMEOUT_SECONDS"]
}
JSON
)"

command_id="$(aws ssm send-command \
  --instance-ids "$instance_id" \
  --document-name AWS-RunShellScript \
  --comment "Deploy ${IMAGE_TAG:0:12}" \
  --parameters "$parameters" \
  --query Command.CommandId --output text)"

echo "Sent deploy of $IMAGE_TAG to $instance_id (command $command_id)"

deadline=$((SECONDS + TIMEOUT_SECONDS + 60))
status="Pending"
while (( SECONDS < deadline )); do
  sleep 5
  status="$(aws ssm get-command-invocation --command-id "$command_id" --instance-id "$instance_id" \
    --query Status --output text 2> /dev/null || echo Pending)"
  case "$status" in
    Pending|InProgress|Delayed) continue ;;
    *) break ;;
  esac
done

aws ssm get-command-invocation --command-id "$command_id" --instance-id "$instance_id" \
  --query '[StandardOutputContent, StandardErrorContent]' --output text || true

if [[ "$status" == "Pending" || "$status" == "InProgress" || "$status" == "Delayed" ]]; then
  aws ssm cancel-command --command-id "$command_id" --instance-ids "$instance_id" || true
  status="TimedOut"
fi

echo "Deploy status: $status"
[[ "$status" == "Success" ]]
