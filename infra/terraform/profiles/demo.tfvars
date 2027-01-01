# Free and consumption tiers, apart from API Management Basic v2, at about £3.76 a day in UK South while it exists, and Content
# Safety S0, paid per check. Tear down the same day. The cost centre, the operations team, the image tag and the Entra
# client ids come from TF_VAR_cost_center, TF_VAR_ops_team, TF_VAR_image_tag and TF_VAR_entra_client_ids.
profile     = "demo"
criticality = "low"

search_sku                = "free"
document_intelligence_sku = "F0"
storage_replication       = "LRS"
public_network_access     = true
sql_use_free_offer        = true
cosmos_free_tier          = true

# F0's 5,000 checks a month would run out within one evaluation run, and the guard fails closed.
content_safety_sku = "S0"
