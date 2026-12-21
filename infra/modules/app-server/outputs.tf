output "role_arn" {
  value = aws_iam_role.this.arn
}

output "role_name" {
  value = aws_iam_role.this.name
}

output "instance_id" {
  value = var.instance_enabled ? aws_instance.this[0].id : null
}

output "public_ip" {
  value = var.instance_enabled ? aws_eip.this[0].public_ip : null
}
