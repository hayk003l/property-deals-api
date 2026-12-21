module "github_deploy_role" {
  source = "../modules/github-deploy-role"

  name                   = var.project
  github_repository      = var.github_repository
  github_oidc_repository = var.github_oidc_repository
  github_branch          = "main"
  ecr_repository_arns    = values(module.registry.repository_arns)
  instance_tag_key       = "App"
  instance_tag_value     = var.project
}
