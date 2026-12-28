import json
from make import report
long1="E11000 duplicate key error collection: BreakfastDb.recipes index: name_1 dup key: { name: \"Alpha\" }"
long2=long1.replace("Alpha","Bravo")
calls=[]
for a in ("250.00","1000.50","75000.25"): calls.append(("loans","MongoDB","{}",'[{ "_id" : { "$oid" : "65a1b2c3d4e5f60718293a4b" }, "CurrentAmount" : { "$numberDecimal" : "%s" }, "At" : { "$date" : "2026-12-27T09:41:43.138Z" } }]'%a))
calls.append(("loans-fam","MongoDB",'{ "query" : { "_id" : 1 } }','{ "lastErrorObject" : { "n" : 1 }, "value" : { "_id" : 1, "CurrentAmount" : { "$numberDecimal" : "1200.00" } } }'))
calls.append(("loans-ins","MongoDB",'{ "documents" : [{ "_id" : 2, "CurrentAmount" : { "$numberDecimal" : "9.99" } }] }','{ "n" : 1 }'))
calls.append(("loans-upd","MongoDB",'{ "updates" : [{ "q" : { "_id" : 2 }, "u" : { "$set" : { "CurrentAmount" : { "$numberDecimal" : "19.99" } } } }] }','{ "n" : 1, "nModified" : 1 }'))
for t in (long1,long2): calls.append(("errs",None,"{}",json.dumps({"message":t})))
for t in ("0.00001234","0.00005678"): calls.append(("rates",None,"{}",'{"rate":%s}'%t))
for t in ("1234567890123456789","1234567890123456790"): calls.append(("ids",None,"{}",'{"id":%s}'%t))
for t in ("0.1","0.2"): calls.append(("strs",None,"{}",'{"q":"%s"}'%t))
report("verbs.json",calls)
C=[]
def c(*a): C.append(dict(id=" ".join(a[0:1]+a[2:]),args=list(a)))
R="verbs.json"
c("values",R,"--service","loans","--path","$[*].CurrentAmount")
c("values",R,"--service","loans","--path","$[*].CurrentAmount","--stats")
c("values",R,"--service","loans","--path","$[*].CurrentAmount.$numberDecimal","--stats")
c("values",R,"--service","strs","--path","$.q","--stats")
c("values",R,"--service","loans","--path","$..CurrentAmount","--both")
c("grep",R,"1000.5","--number")
c("grep",R,"1200","--number")
c("body",R,"s0/i1","--keys")
c("body",R,"s0/i1","--path","$[0].CurrentAmount")
c("values",R,"--service","errs","--path","$.message")
c("values",R,"--service","rates","--path","$.rate","--stats")
c("values",R,"--service","ids","--path","$.id","--stats")
open("verbs.jsonl","w",encoding="utf-8").write("\n".join(json.dumps(x) for x in C))
