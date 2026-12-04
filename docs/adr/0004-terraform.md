# 4. Use Terraform rather than Bicep

**Status:** accepted, December 2026

## Context

The Azure resources and policies need to be defined in code. Bicep and Terraform can both do that.

## Decision

Use Terraform with the azurerm provider.

## Consequences

Checkov and tflint can check the configuration before it is deployed. Unlike Bicep, Terraform needs a state file, which has to be stored securely. New Azure features can also reach Bicep first.
