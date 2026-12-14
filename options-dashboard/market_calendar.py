#!/usr/bin/env python3
"""NYSE trading-day check (replaces the Tradier market calendar).

Usage:
    python3 market_calendar.py            # today in America/New_York
    python3 market_calendar.py 2026-12-25

Prints "open", "early-close 13:00" or "closed: <reason>" and exits 0 when the
market trades that day, 1 when it is closed. Holidays cross-checked against the
Tradier market calendar (Nov-Dec 2026, Mar and Jul 2027). Extend the tables
before 2028.
"""
import datetime as dt
import sys
from zoneinfo import ZoneInfo

HOLIDAYS = {
    "2026-01-01": "New Year's Day", "2026-01-19": "MLK Day", "2026-02-16": "Presidents' Day",
    "2026-04-03": "Good Friday", "2026-05-25": "Memorial Day", "2026-06-19": "Juneteenth",
    "2026-07-03": "Independence Day (observed)", "2026-09-07": "Labor Day",
    "2026-11-26": "Thanksgiving", "2026-12-25": "Christmas",
    "2027-01-01": "New Year's Day", "2027-01-18": "MLK Day", "2027-02-15": "Presidents' Day",
    "2027-03-26": "Good Friday", "2027-05-31": "Memorial Day", "2027-06-18": "Juneteenth (observed)",
    "2027-07-05": "Independence Day (observed)", "2027-09-06": "Labor Day",
    "2027-11-25": "Thanksgiving", "2027-12-24": "Christmas (observed)",
}
EARLY_CLOSE = {"2026-11-27", "2026-12-24", "2027-11-26"}


def status(day):
    key = day.isoformat()
    if day.year > 2027:
        return "unknown: holiday table ends 2027 — extend market_calendar.py", True
    if day.weekday() >= 5:
        return "closed: weekend", False
    if key in HOLIDAYS:
        return f"closed: {HOLIDAYS[key]}", False
    if key in EARLY_CLOSE:
        return "early-close 13:00", True
    return "open", True


def main():
    day = (dt.date.fromisoformat(sys.argv[1]) if len(sys.argv) > 1
           else dt.datetime.now(ZoneInfo("America/New_York")).date())
    text, trades = status(day)
    print(f"{day} {text}")
    sys.exit(0 if trades else 1)


if __name__ == "__main__":
    main()
