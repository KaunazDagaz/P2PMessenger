variable "github_owner" {
  type        = string
  description = "GitHub owner or organization name."
  default     = "KaunazDagaz"
}

variable "repository_name" {
  type        = string
  description = "Target GitHub repository name."
  default     = "P2PMessenger"
}

variable "environment_name" {
  type        = string
  description = "Target GitHub Actions environment name (dev, test, or production)."

  validation {
    condition     = contains(["dev", "test", "production"], var.environment_name)
    error_message = "environment_name must be one of: dev, test, production."
  }
}

variable "environment_version" {
  type        = string
  description = "Semantic version of the environment definition."

  validation {
    condition     = can(regex("^[0-9]+\\.[0-9]+\\.[0-9]+(-[0-9A-Za-z.-]+)?$", var.environment_version))
    error_message = "environment_version must follow semantic versioning (for example, 1.0.0)."
  }
}

variable "build_configuration" {
  type        = string
  description = "Expected .NET build configuration for this environment."
}

variable "signing_mode" {
  type        = string
  description = "Artifact signing mode used in this environment."
}

variable "wait_timer" {
  type        = number
  description = "Wait timer in minutes before deployments proceed."
  default     = 0
}

variable "branch_patterns" {
  type        = set(string)
  description = "Branch name patterns allowed to deploy to this environment."
  default     = []
}

variable "tag_patterns" {
  type        = set(string)
  description = "Tag name patterns allowed to deploy to this environment."
  default     = []
}
