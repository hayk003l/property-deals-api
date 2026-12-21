variable "region" {
  type    = string
  default = "eu-north-1"
}

variable "project" {
  type    = string
  default = "property-deals"
}

variable "vpc_cidr" {
  type    = string
  default = "10.20.0.0/16"
}

variable "github_repository" {
  type    = string
  default = "hayk003l/property-deals-api"
}

variable "github_oidc_repository" {
  type    = string
  default = "hayk003l@167113307/property-deals-api@1468495309"
}

variable "demo_enabled" {
  type    = bool
  default = false
}

variable "log_retention_days" {
  type    = number
  default = 14
}

variable "document_cors_allowed_origins" {
  type    = list(string)
  default = []
}
