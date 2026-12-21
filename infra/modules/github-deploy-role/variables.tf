variable "name" {
  type = string
}

variable "github_repository" {
  type = string
}

variable "github_oidc_repository" {
  type = string

  validation {
    condition     = can(regex("^[^/@]+@[0-9]+/[^/@]+@[0-9]+$", var.github_oidc_repository))
    error_message = "Use the form owner@owner-id/repository@repository-id, as GitHub puts it in the OIDC subject."
  }
}

variable "github_branch" {
  type    = string
  default = "main"
}

variable "ecr_repository_arns" {
  type = list(string)
}

variable "instance_tag_key" {
  type = string
}

variable "instance_tag_value" {
  type = string
}
