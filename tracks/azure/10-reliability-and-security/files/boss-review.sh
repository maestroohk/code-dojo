# Boss: the production review. Defender for Cloud recommendations, policy compliance, and the Bicep as deployed.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/review
python3 "$DOJO_FILES/review.py" recommendations > ~/review/recommendations.json
python3 "$DOJO_FILES/review.py" compliance > ~/review/compliance.json
infra boss-main.bicep main.bicep
