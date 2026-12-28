# Writes a minimal TestRunReport.json: one scenario, one call per (label, category, body).
import json, sys, uuid
def report(path, calls, version="5.35.2"):
    its=[]
    for n,(svc,cat,req,resp) in enumerate(calls):
        rr=str(uuid.UUID(int=n+1)); t=f"2026-12-27T10:00:{n%60:02d}.0000000+00:00"
        base=dict(serviceName=svc,callerName="Api",uri=f"db:///x/{svc}",traceId=str(uuid.UUID(int=999)),requestResponseId=rr,timestamp=t,metaType="Default")
        if cat: base["dependencyCategory"]=cat
        its.append({"type":"Request","method":"Find",**base,**({"content":req} if req is not None else {})})
        its.append({"type":"Response","method":"Find",**base,"statusCode":200,"statusText":"OK",**({"content":resp} if resp is not None else {})})
    d={"formatVersion":1,"kronikolVersion":version,"suite":"S","startTime":"2026-12-27T10:00:00Z","endTime":"2026-12-27T10:01:00Z",
       "features":[{"name":"F","scenarios":[{"id":"t0","stableId":"aaaaaaaaaaaaaaaa","name":"Sc","result":"Passed","durationSeconds":1.0,"isHappyPath":True,"steps":[],"diagrams":[],"httpInteractions":its}]}]}
    open(path,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False))
