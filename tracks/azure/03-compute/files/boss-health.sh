# Boss, step 2: the web app went fully down during a 3-minute database failover. The artefacts are the activity
# log and the health check metric, and the app's Bicep in ~/infra/main.bicep.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
cat > ~/incident/activity-log.txt <<'EOF'
03:12:05  sql-shop-prod      Failover group fog-shop: planned failover started (3 min)
03:13:02  app-shop-web       HealthCheckStatus 0 % (1 of 1 instances unhealthy, path /healthz/ready -> 503)
03:13:04  app-shop-web       Instance RD0003FF1A2B3C taken out of rotation: health check failed 2 times
03:13:04  app-shop-web       No healthy instance left: requests fail with 503 until the instance recovers
03:15:10  sql-shop-prod      Failover completed
03:21:40  app-shop-web       Instance replaced (unhealthy too long); cold start 48 s
EOF
cat > ~/incident/notes.md <<'EOF'
- /healthz/live  checks the process only (always 200 while it runs)
- /healthz/ready checks the process and the SQL database (503 when SQL is unreachable)
EOF
infra health.bicep main.bicep
