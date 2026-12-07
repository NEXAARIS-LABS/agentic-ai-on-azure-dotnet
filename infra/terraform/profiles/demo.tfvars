# Free and consumption tiers. Cost centre, operations team and the SQL administrator group come from
# TF_VAR_cost_center, TF_VAR_ops_team and TF_VAR_sql_administrator.
profile     = "demo"
criticality = "low"

search_sku                = "free"
content_safety_sku        = "F0"
document_intelligence_sku = "F0"
storage_replication       = "LRS"
public_network_access     = true
sql_use_free_offer        = true
cosmos_free_tier          = true
