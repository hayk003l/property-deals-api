output "vpc_id" {
  value = module.network.vpc_id
}

output "public_subnet_id" {
  value = module.network.public_subnet_id
}

output "private_subnet_ids" {
  value = module.network.private_subnet_ids
}

output "app_security_group_id" {
  value = module.network.app_security_group_id
}

output "db_security_group_id" {
  value = module.network.db_security_group_id
}

output "documents_bucket" {
  value = module.documents.bucket_name
}

output "ecr_repository_urls" {
  value = module.registry.repository_urls
}

output "ssm_parameter_names" {
  value = module.secrets.parameter_names
}

output "log_groups" {
  value = [for group in aws_cloudwatch_log_group.app : group.name]
}

output "demo_enabled" {
  value = var.demo_enabled
}

output "db_address" {
  value = var.demo_enabled ? module.database[0].address : null
}

output "instance_role_arn" {
  value = module.app_server.role_arn
}

output "github_deploy_role_arn" {
  value = module.github_deploy_role.role_arn
}

output "instance_id" {
  value = module.app_server.instance_id
}

output "public_ip" {
  value = module.app_server.public_ip
}

output "db_engine_version" {
  value = var.demo_enabled ? module.database[0].engine_version : null
}
