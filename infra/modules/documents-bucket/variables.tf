variable "bucket_name" {
  type = string
}

variable "cors_allowed_origins" {
  type    = list(string)
  default = []
}

variable "abort_incomplete_uploads_after_days" {
  type    = number
  default = 1
}
