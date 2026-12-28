import json
from make import report
M,D="MongoDB","DynamoDB"
S={ # id: (category, value json)
 "a1-number":(None,'1000.50'),
 "a2-mdec":(M,'{ "$numberDecimal" : "1000.50" }'),
 "a3-mlong":(M,'{ "$numberLong" : "1000" }'),
 "a4-mint":(M,'{ "$numberInt" : "1000" }'),
 "a5-mdbl":(M,'{ "$numberDouble" : "1000.5" }'),
 "a6-mnan":(M,'{ "$numberDouble" : "NaN" }'),
 "b1-mdate":(M,'{ "$date" : "2026-12-27T09:41:43.138Z" }'),
 "b2-mdatems":(M,'{ "$date" : { "$numberLong" : "1798364503138" } }'),
 "c1-moid":(M,'{ "$oid" : "65a1b2c3d4e5f60718293a4b" }'),
 "c2-muuid":(M,'{ "$uuid" : "0f8fad5b-d9cb-469f-a165-70867728950e" }'),
 "d1-dynn":(D,'{"N":"1000.50"}'),"d2-dyns":(D,'{"S":"Ready"}'),"d3-dynbool":(D,'{"BOOL":true}'),"d4-dynnull":(D,'{"NULL":true}'),
 "e1-strnum":(None,'"1000.50"'),"e2-phone":(None,'"07700900000"'),"e3-strdate":(None,'"2026-12-27T09:41:43.138Z"'),"e4-strdateoff":(None,'"2026-12-27T11:41:43.138+02:00"'),"e5-word":(None,'"Ready"'),
 "f1-big":(None,'9007199254740993'),"f2-snow":(None,'1234567890123456789'),
 "g1-obj":(None,'{"code":"X","n":1}'),"g2-arr":(None,'[1,2,3]'),"g3-empty":(None,'[]'),"g4-null":(None,'null'),"g5-bool":(None,'true'),
 "h1-plainN":(None,'{"N":"1000.50"}'),
}
report("matrix.json",[(k,c,"{}",'{ "v" : %s }'%v) for k,(c,v) in S.items()])
C=[]
def w(s,clause,want,tag): C.append(dict(id=f"{tag:9} {s:13} {clause}",args=["interactions","matrix.json","--service",s,"--where",clause,"--count"],want=str(want)))
# wrapped numbers
for s,eq in (("a2-mdec","1000.5"),("a3-mlong","1000"),("a4-mint","1000"),("a5-mdbl","1000.50"),("d1-dynn","1000.5")):
    w(s,f"$.v = {eq}",1,"wrapped"); w(s,f"$.v != {eq}",0,"wrapped"); w(s,"$.v > 500",1,"wrapped"); w(s,"$.v <= 500",0,"wrapped")
w("a6-mnan","$.v > 500",0,"wrapped"); w("a6-mnan","$.v = NaN",1,"wrapped")
# wrapped dates, ids, text, booleans, null
for s in ("b1-mdate","b2-mdatems"):
    w(s,"$.v > 2099-01-01",0,"wrapped"); w(s,"$.v < 2099-01-01",1,"wrapped"); w(s,"$.v = 2026-12-27T09:41:43.138Z",1,"wrapped"); w(s,"$.v != 2026-12-27T09:41:43.138Z",0,"wrapped")
w("c1-moid","$.v = 65a1b2c3d4e5f60718293a4b",1,"wrapped"); w("c1-moid","$.v != 65a1b2c3d4e5f60718293a4b",0,"wrapped")
w("c2-muuid","$.v = 0f8fad5b-d9cb-469f-a165-70867728950e",1,"wrapped"); w("c2-muuid","$.v != 0f8fad5b-d9cb-469f-a165-70867728950e",0,"wrapped")
w("d2-dyns","$.v = Ready",1,"wrapped"); w("d2-dyns","$.v != Ready",0,"wrapped"); w("d3-dynbool","$.v = true",1,"wrapped"); w("d3-dynbool","$.v != true",0,"wrapped"); w("d4-dynnull","$.v = null",1,"wrapped")
# text that writes a number or a date
w("e1-strnum","$.v = 1000.5",1,"text"); w("e1-strnum","$.v != 1000.5",0,"text"); w("e1-strnum","$.v > 500",1,"text"); w("a2-mdec","$.v.$numberDecimal > 500",1,"text")
w("e3-strdate","$.v > 2026-12-27T09:41:43Z",1,"text"); w("e4-strdateoff","$.v = 2026-12-27T09:41:43.138Z",1,"text"); w("e4-strdateoff","$.v > 2026-12-27T10:00:00Z",0,"text")
# must stay as they are
w("a1-number","$.v = 1000.5",1,"keep"); w("a1-number","$.v > 500",1,"keep"); w("e2-phone","$.v = 07700900000",1,"keep"); w("e5-word","$.v = ready",1,"keep")
w("g1-obj","$.v != null",1,"keep"); w("g2-arr","$.v != null",1,"keep"); w("g4-null","$.v = null",1,"keep"); w("g3-empty","$.v = []",1,"keep"); w("g2-arr","$.v != []",1,"keep"); w("g5-bool","$.v = true",1,"keep"); w("g1-obj","$.v exists",1,"keep")
w("e1-strnum",'$.v = "1000.5"',0,"keep"); w("e1-strnum",'$.v = "1000.50"',1,"keep")
# exact numbers
w("f1-big","$.v = 9007199254740992",0,"exact"); w("f1-big","$.v = 9007199254740993",1,"exact"); w("f1-big","$.v > 9007199254740992",1,"exact"); w("f2-snow","$.v = 1234567890123456780",0,"exact")
# a container against a scalar is never ordered as text
w("g2-arr","$.v > abc",0,"container"); w("g1-obj","$.v > 2099-01-01",0,"container"); w("g1-obj","$.v > abc",0,"container")
open("matrix.jsonl","w",encoding="utf-8").write("\n".join(json.dumps(c) for c in C))
