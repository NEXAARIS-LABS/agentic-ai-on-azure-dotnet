#Requires -Version 7.2
# A stand-in for Azure's public price list (https://prices.azure.com/api/retail/prices), for the offline tests. Each
# suite's Invoke-RestMethod stand-in hands it the address of a price request. It answers with the prices below, read
# from the list in pounds on 31 December 2026, and records every address asked for, so a test can show that none
# names the subscription.
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidGlobalVars', '', Justification = 'The stand-ins are called from the scripts under test, in their scopes.')]
param()

# Region, then the product the filter names: the price of one unit of the meter the scripts ask for.
$global:RecordedRetailPrices = @{
    'uksouth|API Management'       = 0.1567
    'swedencentral|API Management' = 0.2059
    'uksouth|Content Safety'       = 0.2859
    'swedencentral|Content Safety' = 0.2859
}
$global:RetailPriceRequests = [Collections.Generic.List[string]]::new()
# Set to $true for a price list that can't be reached.
$global:RetailPricesDown = $false

function global:Test-RetailPriceRequest([string] $Uri) { $Uri -like 'https://prices.azure.com/api/retail/prices*' }

# The answer to one request, shaped as the price list gives it: Items, each with retailPrice and unitOfMeasure.
function global:Get-RetailPriceAnswer([string] $Uri) {
    $global:RetailPriceRequests.Add($Uri)
    if ($global:RetailPricesDown) { throw [Net.Http.HttpRequestException]::new('No such host is known. A made-up failure.') }
    $filter = [uri]::UnescapeDataString($Uri)
    $region = if ($filter -match "armRegionName eq '([a-z0-9]+)'") { $Matches[1] } else { '' }
    $product = if ($filter -match "serviceName eq 'API Management'") { 'API Management' } elseif ($filter -match "productName eq 'Content Safety'") { 'Content Safety' } else { '' }
    $unit = if ($product -eq 'API Management') { '1 Hour' } else { '1K' }
    $price = $global:RecordedRetailPrices["$region|$product"]
    if ($null -eq $price) { return [pscustomobject]@{ Items = @(); Count = 0 } }
    return [pscustomobject]@{ Items = @([pscustomobject]@{ retailPrice = $price; unitOfMeasure = $unit; armRegionName = $region }); Count = 1 }
}
