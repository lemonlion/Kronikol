# A large report: 6,000 calls, each reply a batch of 60 documents with a decimal, a date, an id, a string amount and some text.
import sys,random; sys.path.insert(0,'..'); from make import report
random.seed(1); calls=[]
for n in range(500):
    docs=", ".join('{ "_id" : { "$oid" : "%024x" }, "CurrentAmount" : { "$numberDecimal" : "%.2f" }, "At" : { "$date" : "2026-12-%02dT09:41:43.%03dZ" }, "Text" : "%.2f", "n" : %d, "Name" : "customer number %d", "Lines" : [{ "sku" : "A%d", "qty" : %d }] }'%(random.getrandbits(90),random.random()*1e5,1+n%27,random.randrange(1000),random.random()*1e3,random.randrange(10**6),n,n,n%7) for _ in range(60))
    calls.append(("MongoDB","MongoDB",'{ "filter" : { "n" : %d } }'%n,"["+docs+"]"))
report("mid.json",calls)
