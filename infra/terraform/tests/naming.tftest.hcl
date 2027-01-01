# The naming module's length checks, which a region's name can break: Cosmos DB account names allow 44 characters. The
# module only builds names, so no provider is needed and nothing is reached. The seed is made up.
run "swedencentral_fits_the_demo_profile" {
  command = plan

  module {
    source = "./modules/naming"
  }

  variables {
    workload    = "agenticai"
    environment = "demo"
    region      = "swedencentral"
    unique_seed = "00000000-0000-0000-0000-000000000000"
  }

  assert {
    condition     = length(output.cosmos_account) == 44
    error_message = "The demo profile's Cosmos DB account name in swedencentral should be exactly 44 characters."
  }
}

run "a_region_with_a_longer_name_is_refused_before_anything_is_created" {
  command = plan

  module {
    source = "./modules/naming"
  }

  variables {
    workload    = "agenticai"
    environment = "demo"
    region      = "germanywestcentral"
    unique_seed = "00000000-0000-0000-0000-000000000000"
  }

  expect_failures = [output.cosmos_account]
}
