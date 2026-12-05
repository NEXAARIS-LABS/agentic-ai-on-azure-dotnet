-- Makes Data API builder's managed identity a database user that can only read the reporting views.
--
-- Run it in the business database, after the migrations, signed in as a member of the Entra ID group that
-- administers the server. Replace the name with the identity's name from Terraform (id-...-dab). CREATE USER
-- doesn't take a variable, so the name is written into the statement.
--
-- The migrations create the reporting_reader role, which has SELECT on the reporting schema and nothing else.
-- Locally, the data_api_reader login has the same role.

IF USER_ID(N'id-agenticai-demo-uksouth-001-dab') IS NULL
    CREATE USER [id-agenticai-demo-uksouth-001-dab] FROM EXTERNAL PROVIDER;

ALTER ROLE reporting_reader ADD MEMBER [id-agenticai-demo-uksouth-001-dab];
