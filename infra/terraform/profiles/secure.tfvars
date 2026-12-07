# Private networking. Cost centre, operations team and the SQL administrator group come from
# TF_VAR_cost_center, TF_VAR_ops_team and TF_VAR_sql_administrator.
profile     = "secure"
criticality = "medium"

# The services can't be reached until stage 6 adds private endpoints.
search_sku                = "basic"
content_safety_sku        = "S0"
document_intelligence_sku = "S0"
storage_replication       = "GRS"
public_network_access     = false
sql_use_free_offer        = false
cosmos_free_tier          = false
