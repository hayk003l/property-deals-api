variable "repository_names" {
  type = set(string)
}

variable "images_to_keep" {
  type    = number
  default = 10
}

variable "untagged_expiry_days" {
  type    = number
  default = 1
}
