#!/usr/bin/env python3
"""Checks for the SAS lesson. Prints "ok" or what is wrong.
  sascheck.py expiry FILE   the SAS URL in FILE expires within 65 minutes from now (and not in the past)"""
import datetime as dt
import os
import sys
import urllib.parse


def expiry(path):
    path = os.path.expanduser(path)
    if not os.path.exists(path):
        return "%s does not exist yet" % path
    url = open(path, encoding="utf-8").read().strip()
    q = urllib.parse.parse_qs(urllib.parse.urlparse(url).query)
    if "se" not in q:
        return "the URL has no se= (signed expiry): is the SAS token appended after a ?"
    se = q["se"][0].replace("Z", "+00:00")
    try:
        when = dt.datetime.fromisoformat(se)
    except ValueError:
        return "cannot read the expiry %s" % q["se"][0]
    if when.tzinfo is None:
        when = when.replace(tzinfo=dt.timezone.utc)
    left = (when - dt.datetime.now(dt.timezone.utc)).total_seconds() / 60
    if left <= 0:
        return "the SAS has already expired"
    if left > 65:
        return "the SAS is valid for %d more minutes: keep it to one hour" % left
    return "ok"


if __name__ == "__main__":
    print({"expiry": expiry}[sys.argv[1]](*sys.argv[2:]))
