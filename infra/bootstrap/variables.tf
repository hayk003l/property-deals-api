variable "region" {
  type    = string
  default = "eu-north-1"
}

variable "project" {
  type    = string
  default = "property-deals"
}

variable "cloudtrail_log_retention_days" {
  type    = number
  default = 365
}
