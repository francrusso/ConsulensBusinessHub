"""Tidio OpenAPI probe (read-only).

Checks whether the conversation/ticket endpoints are reachable with the current plan.
Prints ONLY HTTP status codes, item counts and rate-limit headers: no customer data.

Credentials are read from a local JSON file that must stay outside any repository:
    {"client_id": "ci_...", "client_secret": "cs_..."}

Usage:
    python3 tidio_probe.py                          (asks for credentials, hidden)
    python3 tidio_probe.py ~/.consulens/tidio.json  (reads them from a file)
"""
import getpass
import json
import sys
import urllib.error
import urllib.request

BASE = "https://api.tidio.com/"


def call(path, cid, secret):
    req = urllib.request.Request(BASE + path, headers={
        "X-Tidio-Openapi-Client-Id": cid,
        "X-Tidio-Openapi-Client-Secret": secret,
        "Accept": "application/json; version=1",
    })
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, json.load(r), r.headers
    except urllib.error.HTTPError as e:
        try:
            body = json.load(e)
        except Exception:
            body = {}
        return e.code, body, e.headers


def report(label, status, body, headers, key=None):
    line = f"{label:<38} HTTP {status}"
    if status == 200 and key:
        items = body.get(key) or []
        more = (body.get("meta") or {}).get("cursor") is not None
        line += f"  elementi: {len(items)}{'+ (altre pagine)' if more else ''}"
    elif status != 200:
        codes = [e.get("code") for e in body.get("errors", []) if isinstance(e, dict)]
        line += f"  errore: {', '.join(c for c in codes if c) or '-'}"
    rl = headers.get("x-ratelimit-limit") if headers else None
    if rl:
        line += f"  limite/min: {rl}"
    print(line)


def main():
    if len(sys.argv) > 1:
        cfg = json.load(open(sys.argv[1], encoding="utf-8"))
        cid, secret = cfg["client_id"], cfg["client_secret"]
    else:
        # Interactive: nothing is echoed or stored.
        cid = getpass.getpass("Client ID (ci_...): ").strip()
        secret = getpass.getpass("Client Secret (cs_...): ").strip()

    s, b, h = call("operators", cid, secret)
    report("GET /operators", s, b, h, "operators")

    s, b, h = call("departments", cid, secret)
    report("GET /departments", s, b, h, "departments")

    s, contacts, h = call("contacts", cid, secret)
    report("GET /contacts", s, contacts, h, "contacts")
    if s == 200 and contacts.get("contacts"):
        contact_id = contacts["contacts"][0].get("id")
        s, b, h = call(f"contacts/{contact_id}/messages", cid, secret)
        report("GET /contacts/{id}/messages", s, b, h, "messages")
    else:
        print("GET /contacts/{id}/messages           saltato (nessun contatto leggibile)")

    s, tickets, h = call("tickets", cid, secret)
    report("GET /tickets", s, tickets, h, "tickets")
    if s == 200 and tickets.get("tickets"):
        ticket_id = tickets["tickets"][0].get("id")
        s, b, h = call(f"tickets/{ticket_id}", cid, secret)
        report("GET /tickets/{id}", s, b, h)
    else:
        print("GET /tickets/{id}                     saltato (nessun ticket leggibile)")


if __name__ == "__main__":
    main()
