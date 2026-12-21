module "app_server" {
  source = "../modules/app-server"

  name                 = var.project
  instance_enabled     = var.demo_enabled
  subnet_id            = module.network.public_subnet_id
  security_group_id    = module.network.app_security_group_id
  documents_bucket_arn = module.documents.bucket_arn
  parameter_path       = local.parameter_prefix
  ecr_repository_arns  = values(module.registry.repository_arns)
  log_group_arns       = [for group in aws_cloudwatch_log_group.app : group.arn]
}
