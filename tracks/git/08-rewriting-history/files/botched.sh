# Lesson 3: yesterday's interactive rebase of feature/returns reworded two commits and silently dropped one.
. "$DOJO_FILES/lib.sh"
page_editor
parcel_repo ~/parcel
grow 15
note main "$(git rev-parse main)"
git switch -q -c feature/returns
write parcel/returns.py 'RETURN_WINDOW_DAYS = 30' '' '' 'def can_return(days_since_delivery):' '    return days_since_delivery <= RETURN_WINDOW_DAYS'
commit "returns module"
write parcel/labels.py 'def return_label(order_id):' '    """The text printed on a return label."""' '    return f"RETURN {order_id}"'
commit "Add return labels"
write tests/test_returns.py 'import unittest' '' 'from parcel.returns import can_return' '' '' 'class ReturnTests(unittest.TestCase):' \
  '    def test_inside_window(self):' '        self.assertTrue(can_return(30))' '' '    def test_outside_window(self):' '        self.assertFalse(can_return(31))'
commit "Test the return window"
write docs/returns.md "# Returns" "" "Customers can send a parcel back within 30 days of delivery." "Print the label with the order number on it."
commit "docs"
sed -i 's/^- Quotes for the Netherlands/- Quotes for the Netherlands\n- Returns within 30 days/' CHANGELOG.md
commit "Changelog: returns"
note old-tip "$(git rev-parse HEAD)"
note old-tree "$(git rev-parse 'HEAD^{tree}')"
# The botched clean-up: two rewords, and the labels commit deleted from the todo list by accident.
tick 86400
GIT_SEQUENCE_EDITOR="sed -i -e '/Add return labels/d' -e '/returns module/s/^pick/reword/' -e '/ docs$/s/^pick/reword/'" \
GIT_EDITOR="sed -i -e '1s/^returns module$/Add the return window rule/' -e '1s/^docs$/Document returns/'" \
  git rebase -q -i main
note new-tip "$(git rev-parse HEAD)"
