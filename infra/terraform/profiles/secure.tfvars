# Private networking. Cost centre and operations team come from
# TF_VAR_cost_center and TF_VAR_ops_team.
profile     = "secure"
criticality = "medium"

# The services can't be reached until stage 6 adds private endpoints.
search_sku                = "basic"
document_intelligence_sku = "S0"
storage_replication       = "GRS"
public_network_access     = false
