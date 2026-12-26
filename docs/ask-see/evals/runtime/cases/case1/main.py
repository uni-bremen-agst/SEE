
import json
from datetime import date, timedelta

UNITS = {"d": 1, "w": 7}

def step_of(text):
    return timedelta(days=int(text[:-1]) * UNITS.get(text[-1], 0))

def expand(job, until):
    day = date.fromisoformat(job["start"])
    step = step_of(job["every"])
    runs = []
    while day <= until:
        if not runs or runs[-1] != day:
            runs.append(day)
        day += step
    return runs

with open("jobs.json") as f:
    jobs = json.load(f)
for job in jobs:
    print(job["name"], len(expand(job, date(2026, 12, 31))))
