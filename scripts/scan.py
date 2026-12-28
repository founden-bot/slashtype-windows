"""What antivirus programs say of our own new files, before a release: python3 -I scripts/scan.py <file>...
The key of our free VirusTotal account comes in VIRUSTOTAL_API_KEY. Its terms: only files of our own that we hand in new, never
lookups of other people's, and four calls a minute, which this keeps to. A scan takes two to five minutes; a second run with the
same files reads what is there. Every file handed in becomes public."""
import hashlib, json, os, sys, time, urllib.error, urllib.request, uuid

KEY, last = os.environ["VIRUSTOTAL_API_KEY"], [0.0]


def call(path, data=None, kind=None):
    time.sleep(max(0, last[0] + 15.5 - time.time()))
    last[0] = time.time()
    ask = urllib.request.Request("https://www.virustotal.com/api/v3/" + path, data=data, headers={"x-apikey": KEY, **({"Content-Type": kind} if kind else {})})
    try:
        with urllib.request.urlopen(ask, timeout=60) as answer:
            return json.load(answer)["data"]
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return None
        raise SystemExit(f"VirusTotal answered {error.code} to {path.split('/')[0]}")


def said(results, name):
    """True once the scan is whole."""
    voices = [r for r in results.values() if r["category"] in ("malicious", "suspicious", "undetected", "harmless")]
    if len(voices) < 50:
        return False
    against = sorted((r["engine_name"], r["result"]) for r in voices if r["category"] in ("malicious", "suspicious"))
    print(f"{len(against)} of {len(voices)}  {name}  " + "; ".join(f"{who}: {what}" for who, what in against), flush=True)
    return True


waiting = {}
for path in sys.argv[1:]:
    with open(path, "rb") as file:
        body = file.read()
    sha, name, edge = hashlib.sha256(body).hexdigest(), os.path.basename(path), uuid.uuid4().hex
    known = call("files/" + sha)
    if known and said(known["attributes"].get("last_analysis_results", {}), name):
        continue
    form = (f'--{edge}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\nContent-Type: application/octet-stream\r\n\r\n').encode() + body + f"\r\n--{edge}--\r\n".encode()
    waiting[name] = call("files", form, "multipart/form-data; boundary=" + edge)["id"]
until = time.time() + 900
while waiting and time.time() < until:
    for name, scan in list(waiting.items()):
        found = call("analyses/" + scan)
        if found and found["attributes"]["status"] == "completed" and said(found["attributes"]["results"], name):
            del waiting[name]
if waiting:
    raise SystemExit("still being scanned: " + ", ".join(waiting))
