output "state_bucket" {
  value = aws_s3_bucket.state.id
}

output "cloudtrail_bucket" {
  value = aws_s3_bucket.cloudtrail.id
}

output "cloudtrail_name" {
  value = aws_cloudtrail.main.name
}
