variable "profile" {
  description = "Deployment profile: demo (free and consumption tiers) or secure (private networking)."
  type        = string

  validation {
    condition     = contains(["demo", "secure"], var.profile)
    error_message = "The profile must be demo or secure."
  }
}

variable "location" {
  description = "Azure region. Policy allows UK South and UK West only."
  type        = string
  default     = "uksouth"

  validation {
    condition     = contains(["uksouth", "ukwest"], var.location)
    error_message = "The location must be uksouth or ukwest."
  }
}

variable "criticality" {
  description = "Value of the criticality tag."
  type        = string
}

variable "cost_center" {
  description = "Value of the costcenter tag."
  type        = string
}

variable "ops_team" {
  description = "Value of the opsteam tag."
  type        = string
}
