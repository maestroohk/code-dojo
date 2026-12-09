# Lesson 4: two zone branches and main all appended lines to the same three list files.
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
grow 9
git switch -q -c feature/zone-lu
echo "LU,Luxembourg,645,115" >> parcel/zones.csv
echo "| LU | Luxembourg | 1-2 |" >> docs/zones.md
echo "- Shipping to Luxembourg" >> CHANGELOG.md
commit "Add shipping zone Luxembourg (LU)"
git switch -q -c feature/zone-gr main
echo "GR,Greece,1045,175" >> parcel/zones.csv
echo "| GR | Greece | 4-6 |" >> docs/zones.md
echo "- Shipping to Greece" >> CHANGELOG.md
commit "Add shipping zone Greece (GR)" "Aiko Tanaka"
git switch -q main
grow 3
echo "- Shipping to Spain" >> CHANGELOG.md
commit "Changelog: Spain" "Lena Fischer"
note main "$(git rev-parse main)"
