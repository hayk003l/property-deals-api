resource "aws_cloudwatch_log_group" "app" {
  for_each          = toset(["api", "worker", "platform"])
  name              = "/${var.project}/${each.value}"
  retention_in_days = var.log_retention_days
}
