# Answers (keep away from the assistant under test)

Each was checked by running the program with Python 3.

1. Hang. In jobs.json, job-27 has "every": "1m". UNITS has no "m", so step_of returns zero days and the loop in expand never advances.
2. Data. Order A0412 has unit_price "12,50". Removing the comma reads it as 1250. 2 x (1250 - 12.50) = 2475.00, the whole difference.
3. State. The true total is 17160. The cache is keyed by folder name, not path, so web/assets reuses the size of app/assets (2000 instead of 12900).
4. Long output. In acc17, x1 deposits 500000, x2 withdraws the whole balance, x3 charges back x1. Chargebacks skip the balance check, so acc17 ends at -500000.
