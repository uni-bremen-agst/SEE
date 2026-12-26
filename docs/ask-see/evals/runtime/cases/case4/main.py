
import csv

balances = {}
with open("events.csv", newline="") as f:
    for row in csv.DictReader(f):
        account, amount = row["account"], int(row["cents"])
        if row["kind"] == "withdraw" and balances.get(account, 0) < amount:
            print("rejected", row["id"], account, amount)
            continue
        sign = -1 if row["kind"] in ("withdraw", "chargeback") else 1
        balances[account] = balances.get(account, 0) + sign * amount
        print("applied", row["id"], account, row["kind"], amount, "->", balances[account])

negative = sorted(a for a, v in balances.items() if v < 0)
print("negative accounts:", negative)
