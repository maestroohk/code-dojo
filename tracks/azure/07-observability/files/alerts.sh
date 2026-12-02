# Lesson 3: the reference answer for the join, and a half-written alert rule in ~/infra/alert.bicep.
. "$DOJO_FILES/lib.sh"
expect cause 'AppRequests
| where Name == "POST /orders" and Success == false
| join kind=inner (AppDependencies | where Success == false) on OperationId
| summarize Failures = count() by Target, DependencyResult = ResultCode1'
infra alert.bicep
