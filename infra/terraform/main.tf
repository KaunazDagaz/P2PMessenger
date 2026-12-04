locals {
  environment_variables = {
    ENVIRONMENT_VERSION = var.environment_version
    ENVIRONMENT_TIER    = var.environment_name
    BUILD_CONFIGURATION = var.build_configuration
    SIGNING_MODE        = var.signing_mode
  }
}

resource "github_repository_environment" "env" {
  repository  = var.repository_name
  environment = var.environment_name
  wait_timer  = var.wait_timer

  deployment_branch_policy {
    protected_branches     = false
    custom_branch_policies = true
  }

  lifecycle {
    prevent_destroy = true
  }
}

resource "github_repository_environment_deployment_policy" "branches" {
  for_each = var.branch_patterns

  repository     = var.repository_name
  environment    = github_repository_environment.env.environment
  branch_pattern = each.value
}

resource "github_repository_environment_deployment_policy" "tags" {
  for_each = var.tag_patterns

  repository  = var.repository_name
  environment = github_repository_environment.env.environment
  tag_pattern = each.value
}

resource "github_actions_environment_variable" "vars" {
  for_each = local.environment_variables

  repository    = var.repository_name
  environment   = github_repository_environment.env.environment
  variable_name = each.key
  value         = each.value
}
