-- Members of this role can read the views and nothing else. Locally, the migrator adds Data API builder's
-- login to it. In Azure, infra/sql/managed-identity-user.sql adds the managed identity.
CREATE ROLE reporting_reader AUTHORIZATION dbo;
GRANT SELECT ON SCHEMA::reporting TO reporting_reader;
