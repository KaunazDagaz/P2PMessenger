output "environment" {
  description = "Managed GitHub Actions environment name."
  value       = github_repository_environment.env.environment
}

output "environment_version" {
  description = "Version of the managed environment configuration."
  value       = var.environment_version
}

output "branch_patterns" {
  description = "Branch patterns allowed to deploy to this environment."
  value       = sort(tolist(var.branch_patterns))
}

output "tag_patterns" {
  description = "Tag patterns allowed to deploy to this environment."
  value       = sort(tolist(var.tag_patterns))
}
