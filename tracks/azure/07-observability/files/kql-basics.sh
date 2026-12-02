# Lesson 2 (and its cold rebuild): the reference answers for three questions about the sample workspace.
. "$DOJO_FILES/lib.sh"
expect failures 'AppRequests
| where Success == false
| summarize Failures = count() by Name
| order by Failures desc'
expect slow 'AppRequests
| where TimeGenerated > ago(1h)
| summarize Requests = count(), P95 = percentile(DurationMs, 95) by Name'
expect trend 'AppRequests
| where Name == "POST /orders"
| summarize Total = count(), Failed = countif(Success == false) by bin(TimeGenerated, 10m)
| order by TimeGenerated asc'
cat > ~/queries/example.kql <<'EOF'
// Run me: kql -f ~/queries/example.kql
AppRequests
| where TimeGenerated > ago(15m)
| project TimeGenerated, Name, ResultCode, DurationMs
| take 5
EOF
