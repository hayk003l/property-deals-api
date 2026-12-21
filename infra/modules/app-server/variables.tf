variable "name" {
  type = string
}

variable "instance_enabled" {
  type = bool
}

variable "instance_type" {
  type    = string
  default = "t3.small"
}

variable "root_volume_size_gb" {
  type    = number
  default = 16
}

variable "subnet_id" {
  type = string
}

variable "security_group_id" {
  type = string
}

variable "documents_bucket_arn" {
  type = string
}

variable "parameter_path" {
  type = string
}

variable "ecr_repository_arns" {
  type = list(string)
}

variable "log_group_arns" {
  type = list(string)
}

variable "compose_version" {
  type    = string
  default = "v5.8.1"
}
