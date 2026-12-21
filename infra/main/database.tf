locals {
  database_name           = "property_deals"
  database_admin_username = "pd_admin"
}

module "database" {
  source = "../modules/database"
  count  = var.demo_enabled ? 1 : 0

  identifier        = "${var.project}-db"
  subnet_ids        = module.network.private_subnet_ids
  security_group_id = module.network.db_security_group_id
  database_name     = local.database_name
  admin_username    = local.database_admin_username
  admin_password    = module.secrets.values["db/admin-password"]
}

resource "aws_ssm_parameter" "db_host" {
  count = var.demo_enabled ? 1 : 0
  name  = "${local.parameter_prefix}/db/host"
  type  = "String"
  value = module.database[0].address
}

resource "aws_ssm_parameter" "db_admin_username" {
  count = var.demo_enabled ? 1 : 0
  name  = "${local.parameter_prefix}/db/admin-username"
  type  = "String"
  value = local.database_admin_username
}

resource "aws_ssm_parameter" "db_name" {
  name  = "${local.parameter_prefix}/db/name"
  type  = "String"
  value = local.database_name
}
