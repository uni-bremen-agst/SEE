
import csv

total = 0.0
with open("orders.csv", newline="") as f:
    for row in csv.DictReader(f):
        price = float(row["unit_price"].replace(",", ""))
        total += price * int(row["quantity"])
print(f"total: {total:.2f}")
