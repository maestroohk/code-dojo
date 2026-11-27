# Boss, step 1: the reference answers for the incident questions.
. "$DOJO_FILES/lib.sh"
expect window 'AppRequests
| where Name == "POST /orders" and Success == false
| summarize First = min(TimeGenerated), Last = max(TimeGenerated), Failed = count()'
expect warning 'AppTraces
| where Message has "pool"
| summarize FirstWarning = min(TimeGenerated), Warnings = count()'
