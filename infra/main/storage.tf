module "documents" {
  source = "../modules/documents-bucket"

  bucket_name          = "${var.project}-documents-${local.account_id}"
  cors_allowed_origins = var.document_cors_allowed_origins
}

resource "aws_ssm_parameter" "documents_bucket" {
  name  = "${local.parameter_prefix}/storage/documents-bucket"
  type  = "String"
  value = module.documents.bucket_name
}

module "registry" {
  source = "../modules/registry"

  repository_names = [for image in ["api", "migrations", "worker"] : "${var.project}/${image}"]
}
