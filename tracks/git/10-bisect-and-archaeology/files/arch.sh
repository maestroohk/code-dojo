# Lesson 3: a history with a mechanical rename commit, code that moved between files, a file rename, a deleted
# document and a constant whose value changed three times.
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
grow 6
write docs/customs.md "# Customs" "" "Parcels to Norway, Switzerland and Britain need a customs form (CN22 under 425 euros, CN23 above)." \
  "The sender pays the shipping price; the receiver pays import VAT on delivery." "Never write 'gift' on a commercial parcel."
commit "Write down the customs rules for non-EU parcels" "Aiko Tanaka"
note customs-blob "$(git rev-parse HEAD:docs/customs.md)"
grow 3
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 495/' parcel/quote.py
sed -i 's/1252/1307/' tests/test_quote.py
commit "Raise the express surcharge to 4.95" "Lena Fischer"
grow 3
sed -i 's/\bnet\b/net_cents/g' parcel/quote.py
commit "Rename net to net_cents everywhere" "Lena Fischer"
note mech "$(git rev-parse HEAD)"
grow 3
write parcel/vat.py 'VAT_PERCENT = 21' '' '' 'def with_vat(net_cents):' '    """Add VAT, rounding half up to a whole cent."""' '    return (net_cents * (100 + VAT_PERCENT) + 50) // 100'
write parcel/quote.py 'from .rates import rate' 'from .vat import with_vat' '' 'EXPRESS_CENTS = 495' '' '' \
  'def quote(zone, grams, express=False):' '    """What the customer pays, in cents."""' '    net_cents = rate(zone, grams)' \
  '    if express:' '        net_cents += EXPRESS_CENTS' '    return with_vat(net_cents)'
commit "Move VAT into its own module" "Marco Rossi"
grow 3
git mv parcel/quote.py parcel/pricing.py
sed -i 's/^from .quote import quote/from .pricing import quote/' parcel/cli.py
sed -i 's/^from parcel.quote import quote/from parcel.pricing import quote/' tests/test_quote.py
commit "Rename quote.py to pricing.py" "Marco Rossi"
grow 3
git rm -q docs/customs.md
sed -i 's/^Quotes shipping prices for the web shop\.$/Quotes shipping prices for the web shop (EU zones)./' README.md
commit "Remove outdated docs" "Sam Okafor"
note deleter "$(git rev-parse HEAD)"
grow 3
sed -i 's/^EXPRESS_CENTS = 495/EXPRESS_CENTS = 525/' parcel/pricing.py
sed -i 's/1307/1343/' tests/test_quote.py
commit "Raise the express surcharge to 5.25" "Lena Fischer"
grow 6
note main "$(git rev-parse main)"
