# Private networking, validate-only: the virtual network, private endpoints and private DNS are documented, not built,
# so nothing here can be reached yet. The cost centre, the operations team, the image tag and the Entra client ids
# come from TF_VAR_cost_center, TF_VAR_ops_team, TF_VAR_image_tag and TF_VAR_entra_client_ids.
profile     = "secure"
criticality = "medium"

search_sku                = "basic"
content_safety_sku        = "S0"
document_intelligence_sku = "S0"
storage_replication       = "GRS"
public_network_access     = false
sql_use_free_offer        = false
cosmos_free_tier          = false
