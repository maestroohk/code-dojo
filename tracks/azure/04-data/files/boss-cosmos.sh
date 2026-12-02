# Boss, step 2: Cosmos DB throttles at 20% of its provisioned RU/s. The artefacts are the Normalized RU
# Consumption metric split by partition key range, a sample of 429 diagnostics, and the Bicep.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
cat > ~/incident/normalized-ru.json <<'EOF'
{ "metric": "NormalizedRUConsumption", "container": "orders", "interval": "PT1M", "provisionedRUs": 4000,
  "byPartitionKeyRangeId": [
    { "partitionKeyRangeId": "0", "maxPercent": 100 },
    { "partitionKeyRangeId": "1", "maxPercent": 3 },
    { "partitionKeyRangeId": "2", "maxPercent": 2 },
    { "partitionKeyRangeId": "3", "maxPercent": 4 }
  ],
  "totalRUsConsumedPercent": 27 }
EOF
cat > ~/incident/throttled-requests.json <<'EOF'
[
  { "statusCode": 429, "subStatusCode": 3200, "operation": "Create", "partitionKey": "[\"new\"]", "retryAfterMs": 48, "requestCharge": 0 },
  { "statusCode": 429, "subStatusCode": 3200, "operation": "Create", "partitionKey": "[\"new\"]", "retryAfterMs": 51, "requestCharge": 0 },
  { "statusCode": 429, "subStatusCode": 3200, "operation": "Upsert", "partitionKey": "[\"new\"]", "retryAfterMs": 40, "requestCharge": 0 },
  { "statusCode": 429, "subStatusCode": 3200, "operation": "Create", "partitionKey": "[\"new\"]", "retryAfterMs": 47, "requestCharge": 0 }
]
EOF
cat > ~/incident/queries.md <<'EOF'
Top queries by count (last 24 h):
  SELECT * FROM o WHERE o.customerId = @c ORDER BY o.createdAt DESC     71 %
  SELECT * FROM o WHERE o.id = @id AND o.customerId = @c               22 %
  SELECT * FROM o WHERE o.status = 'new'   (back-office dashboard)       7 %
Distinct customerId values: about 2.1 million. Largest customer: about 9,000 orders.
EOF
infra cosmos.bicep main.bicep
