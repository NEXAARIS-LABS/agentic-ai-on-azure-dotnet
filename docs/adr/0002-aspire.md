# 2. Use Aspire for local orchestration

**Status:** accepted, December 2026

## Context

A fresh clone should run with one command, although the system is made of several services.

## Decision

Use Aspire to start the services, connect them and show their telemetry.

## Consequences

The Aspire dashboard gives logs, traces and metrics with no extra setup. Aspire is used for local development only. Terraform handles deployment.
