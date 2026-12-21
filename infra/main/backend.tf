terraform {
  backend "s3" {
    bucket       = "property-deals-tfstate-841627029527"
    key          = "main/terraform.tfstate"
    region       = "eu-north-1"
    encrypt      = true
    use_lockfile = true
  }
}
