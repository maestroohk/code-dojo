// The shop on Azure: everything for one environment, in one resource group.
// Stage 1 adds the identity and monitoring. Deploy (later): az stack group create ... -f main.bicep -p main.bicepparam
@description('Region for every regional resource')
param location string = resourceGroup().location

output location string = location
