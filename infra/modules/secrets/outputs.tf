output "parameter_names" {
  value = { for key, parameter in aws_ssm_parameter.this : key => parameter.name }
}

output "parameter_arns" {
  value = { for key, parameter in aws_ssm_parameter.this : key => parameter.arn }
}

output "values" {
  value     = { for key, password in random_password.this : key => password.result }
  sensitive = true
}
