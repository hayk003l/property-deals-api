output "address" {
  value = aws_db_instance.this.address
}

output "port" {
  value = aws_db_instance.this.port
}

output "engine_version" {
  value = aws_db_instance.this.engine_version_actual
}
