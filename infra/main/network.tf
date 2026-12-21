module "network" {
  source = "../modules/network"

  name                 = var.project
  vpc_cidr             = var.vpc_cidr
  public_subnet_cidr   = cidrsubnet(var.vpc_cidr, 8, 0)
  private_subnet_cidrs = [cidrsubnet(var.vpc_cidr, 8, 10), cidrsubnet(var.vpc_cidr, 8, 11)]
}
