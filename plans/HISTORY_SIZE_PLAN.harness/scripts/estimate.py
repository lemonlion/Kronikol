"""What the plan's lines would make of the issue's own ledger, from the figures the issue gives and two ratios measured here.

usage: estimate.py
"""
# The issue's figures.
SCENARIOS, RUNS, ROSTERS = 4987, 181, 107
ROSTER_BYTES, RUN_BYTES, SHAPES_BYTES = 45_724_473, 42_311_289, 8_886_957
LAST_ROSTER, LAST_RUN, LAST_CALLSETS = 1_075_556, 461_210, 282_497
CHANGED = 30                    # scenarios new or renamed from one roster to the next, a median
WINDOW_BYTES, WINDOW_ROSTERS = 49_474_014, 34
FRAGMENT, FRAGMENT_REST, FRAGMENT_INDENT = 31_428_086, 1_236_279, 1_842_128
# Measured on the stand-in (results/smaller-lines.txt): what a scenario's description weighs, and what shapes lines become as sets.
DESCRIPTION = 881_519 / 4987
SETS = 539_750 / 10_259_442
MB = 1_000_000

per_scenario = LAST_ROSTER / SCENARIOS
ids = 19                        # "0123456789abcdef",
run = LAST_RUN - LAST_CALLSETS - 13 - (11 * SCENARIOS + 17) - (5 * SCENARIOS + 26) - (SCENARIOS + 14) - 28
print(f"a roster line is {per_scenario:.1f} bytes a scenario; one of ids alone {ids}, {ids * SCENARIOS / 1000:.0f} KB at {SCENARIOS:,}")
print(f"the last run line without call sets, ordered fingerprints, a list of no errors, unknown attempts and the shapes' name: {run:,} bytes")

rosters = ROSTER_BYTES / per_scenario * ids
descriptions = (SCENARIOS + (ROSTERS - 1) * CHANGED) * DESCRIPTION
runs = RUN_BYTES * run / LAST_RUN
sets = SHAPES_BYTES * SETS
total = rosters + descriptions + runs + sets
print(f"the ledger: rosters {rosters / MB:.1f} + scenarios {descriptions / MB:.1f} + runs {runs / MB:.1f} + sets {sets / MB:.1f} = {total / MB:.1f} MB, from {(ROSTER_BYTES + RUN_BYTES + SHAPES_BYTES) / MB:.1f}")

new = CHANGED * DESCRIPTION + SHAPES_BYTES * SETS / RUNS
print(f"a run adds {(run + new) / 1000:.0f} KB, or {(run + new + ids * SCENARIOS) / 1000:.0f} KB with a roster; today 533 to 1,615 KB")
window = 50 * run + WINDOW_ROSTERS * ids * SCENARIOS + (SCENARIOS + WINDOW_ROSTERS * CHANGED) * DESCRIPTION + 50 * SHAPES_BYTES * SETS / RUNS
limit = 50 * 1048576
print(f"50 runs at {SCENARIOS:,} scenarios: {window / MB:.1f} MB, from {WINDOW_BYTES / MB:.1f}; they pass 50 MB at about {limit / (window / SCENARIOS):,.0f} scenarios, today at {limit / (WINDOW_BYTES / SCENARIOS):,.0f}")
print(f"200 runs of 5,000 scenarios, a chart's worth, {WINDOW_ROSTERS / 50:.0%} of them with a roster: {(200 * run + 200 * WINDOW_ROSTERS / 50 * ids * 5000 + 5000 * DESCRIPTION * 2) / MB:.0f} MB")
print(f"rosters as changes from the one before: {(1099 + (ROSTERS - 1) * CHANGED) * per_scenario / MB:.1f} MB, against {(rosters + descriptions) / MB:.1f} for rosters of ids and the scenarios beside them")
print(f"runs until 50 MB from {total / MB:.0f} MB, half of them with a roster: about {(limit - total) / (run + new + ids * SCENARIOS / 2):,.0f}")
print(f"the larger fragment without raw calls: between {FRAGMENT_REST / MB:.1f} MB compact and {(FRAGMENT_REST + FRAGMENT_INDENT) / MB:.1f} MB with all of the file's indentation, from {FRAGMENT / MB:.1f}")
