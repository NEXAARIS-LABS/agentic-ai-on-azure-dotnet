# Data API builder with the Entra ID configuration, for Container Apps. The same version as the AppHost runs
# (src/AppHost/BusinessData.cs), in its variant without root, pinned by digest. It listens on port 5000. The
# configuration holds no secret: the connection string, the issuer and the audience come from environment variables
# that the Terraform sets.
FROM mcr.microsoft.com/azure-databases/data-api-builder:2.1.7-nonroot@sha256:76cf5ae67a955322817ce35091fffaca46b6308edb890a60c981febb647c8dac
COPY dab-config.json /App/dab-config.json
