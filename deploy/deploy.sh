#!/usr/bin/env bash
set -euo pipefail

IMAGE_TAG="${1:?Usage: deploy.sh <image-tag>}"
APP_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PARAMETER_PATH="/property-deals"
COMPOSE=(docker compose --project-directory "$APP_DIR" -f "$APP_DIR/compose.prod.yml")

export HOME="${HOME:-/root}"

imds() {
  local token
  token="$(curl -sSf -X PUT http://169.254.169.254/latest/api/token -H "X-aws-ec2-metadata-token-ttl-seconds: 60")"
  curl -sSf -H "X-aws-ec2-metadata-token: $token" "http://169.254.169.254/latest/$1"
}

AWS_REGION="$(imds meta-data/placement/region)"
PUBLIC_IP="$(imds meta-data/public-ipv4)"
ACCOUNT_ID="$(aws sts get-caller-identity --region "$AWS_REGION" --query Account --output text)"

parameters="$(aws ssm get-parameters-by-path --region "$AWS_REGION" --path "$PARAMETER_PATH" --recursive \
  --with-decryption --query 'Parameters[].[Name,Value]' --output text)"

declare -A settings
while IFS=$'\t' read -r name value; do
  [[ -n "$name" ]] && settings["${name#"$PARAMETER_PATH"/}"]="$value"
done <<< "$parameters"

setting() {
  local value="${settings[$1]:-}"
  if [[ -z "$value" ]]; then
    echo "Parameter $PARAMETER_PATH/$1 is missing. Is the demo turned on?" >&2
    exit 1
  fi
  printf '%s' "$value"
}

REGISTRY="$ACCOUNT_ID.dkr.ecr.$AWS_REGION.amazonaws.com"
SITE_ADDRESS="${SITE_ADDRESS:-${PUBLIC_IP//./-}.sslip.io}"
DB_HOST="$(setting db/host)"
DB_NAME="$(setting db/name)"
DB_ADMIN_USERNAME="$(setting db/admin-username)"
DB_ADMIN_PASSWORD="$(setting db/admin-password)"
DB_MIGRATOR_PASSWORD="$(setting db/migrator-password)"
DB_APP_PASSWORD="$(setting db/app-password)"
JWT_SIGNING_KEY="$(setting jwt/signing-key)"
RABBITMQ_PASSWORD="$(setting rabbitmq/password)"
DOCUMENTS_BUCKET="$(setting storage/documents-bucket)"

export AWS_REGION IMAGE_TAG REGISTRY SITE_ADDRESS DOCUMENTS_BUCKET \
  DB_HOST DB_NAME DB_ADMIN_USERNAME DB_ADMIN_PASSWORD DB_MIGRATOR_PASSWORD DB_APP_PASSWORD \
  JWT_SIGNING_KEY RABBITMQ_PASSWORD

echo "Deploying $IMAGE_TAG to https://$SITE_ADDRESS"

aws ecr get-login-password --region "$AWS_REGION" \
  | docker login --username AWS --password-stdin "$REGISTRY" > /dev/null 2>&1

"${COMPOSE[@]}" --profile jobs pull --quiet

echo "Preparing database users"
"${COMPOSE[@]}" run --rm db-init

echo "Running migrations"
"${COMPOSE[@]}" run --rm migrate

echo "Starting services"
"${COMPOSE[@]}" up -d --wait --wait-timeout 180 --remove-orphans
"${COMPOSE[@]}" exec -T rabbitmq rabbitmqctl change_password property_deals "$RABBITMQ_PASSWORD" > /dev/null

echo "Waiting for https://$SITE_ADDRESS/health/ready"
curl -sSf --retry 20 --retry-delay 3 --retry-all-errors --max-time 10 "https://$SITE_ADDRESS/health/ready" > /dev/null

printf '%s\n' "$IMAGE_TAG" > "$APP_DIR/deployed-tag"
docker images --format "{{.Repository}}:{{.Tag}}" \
  | grep "^$REGISTRY/" | grep -v ":$IMAGE_TAG$" | xargs -r docker rmi > /dev/null || true
docker image prune -f > /dev/null

echo "Deployed $IMAGE_TAG: https://$SITE_ADDRESS"
