"""How often a run of n distinct templated bodies holds a shared 8-digit address, counted rather than computed (about 20 s).

Usage: python birthday.py
"""
import hashlib
import math
from concurrent.futures import ProcessPoolExecutor


def runs(job):
    seed, n, trials = job
    hit = 0
    for trial in range(trials):
        base = hashlib.sha1(b'{"id":"')
        seen = set()
        for i in range(n):
            h = base.copy()
            h.update(b'%d-%d-%d","status":"APPROVED","amount":12.5}' % (seed, trial, i))
            seen.add(h.digest()[:4])
        hit += len(seen) < n
    return hit


if __name__ == "__main__":
    with ProcessPoolExecutor(8) as pool:
        for n, trials in ((23_650, 1_600), (77_000, 400)):
            hits = sum(pool.map(runs, [(seed, n, trials // 8) for seed in range(8)]))
            p = 1 - math.exp(-n * n / 2 ** 33)
            print(f"n = {n:,}: {hits} of {trials} runs hold a shared address = {hits / trials:.1%}; the birthday bound says {p:.1%} "
                  f"(one standard error {math.sqrt(p * (1 - p) / trials):.1%})")
    p = 1 - math.exp(-23_650 ** 2 / 2 ** 33)
    print(f"two or more of three such runs: {3 * p * p * (1 - p) + p ** 3:.1%}; given that the first held one: {1 - (1 - p) ** 2:.1%}")
