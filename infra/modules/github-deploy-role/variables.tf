variable "name" {
  type = string
}

variable "github_repository" {
  type = string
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
