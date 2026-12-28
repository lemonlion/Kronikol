# Lays the tables of several parts of mutate.py together, into mutations.tsv beside this script: python together.py <mutations.tsv> ...
# Each part leaves the rows it did not run as it found them, so the rows come from the part that ran them: the i-th file is part i.
import os, re, sys

here = os.path.dirname(os.path.abspath(__file__))
order = re.findall(r'(?m)^    \("(M\d+)"', open(f"{here}/mutate.py", encoding="utf-8").read())
tables = [{line.split("\t")[0]: line for line in open(path, encoding="utf-8").read().splitlines()[1:]} for path in sys.argv[1:]]
rows = [tables[place % len(tables)].get(ident, f"{ident}\t\t0\tNOT RUN") for place, ident in enumerate(order)]
open(f"{here}/mutations.tsv", "wb").write(("id\twhat it does\tfacts run\tresult\n" + "\n".join(rows) + "\n").encode("utf-8"))
print(len(rows), "mutants,", sum("caught by" in row for row in rows), "caught;", [row for row in rows if "caught by" not in row])
