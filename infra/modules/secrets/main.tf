resource "random_password" "this" {
  for_each = var.generated_secrets
  length   = each.value
  special  = false
}

resource "aws_ssm_parameter" "this" {
  for_each = var.generated_secrets
  name     = "${var.prefix}/${each.key}"
  type     = "SecureString"
  tier     = "Standard"
  value    = random_password.this[each.key].result
}
