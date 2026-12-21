locals {
  parameter_prefix = "/${var.project}"
}

module "secrets" {
  source = "../modules/secrets"

  prefix = local.parameter_prefix
  generated_secrets = {
    "db/admin-password"    = 32
    "db/app-password"      = 32
    "db/migrator-password" = 32
    "jwt/signing-key"      = 64
    "rabbitmq/password"    = 32
  }
}
