"""ActiveCampaign export through the API v3 (REQ-CRM-008, D-121, D-124): everything linked to the contacts, for the Hub import.

The contacts come from the CSV export of the ActiveCampaign site (ContattiAC.csv). This script reads, through the API,
what that export does not have: deals of every status (open, won, lost) with their custom fields, pipelines and stages,
users, notes, list subscriptions (unsubscribes). Read only: nothing is changed in ActiveCampaign.

The key is read from environment variables, never from the command line or a file in the repository:
    export AC_API_URL="https://<account>.api-us1.com"      (Impostazioni > Sviluppatore > URL)
    export AC_API_TOKEN="..."                               (Impostazioni > Sviluppatore > Chiave)
Unset it when done (unset AC_API_TOKEN).

The files contain customers' personal data: keep the output folder outside the repository and delete it once the
import into the Hub is verified (SECURITY.md, D-121). Only the fields the Hub needs are written: identity documents,
Stripe/PayPal ids, IP addresses and user agents are dropped here (D-121).

Only the Python standard library is used. At most 4 requests per second (the limit is 5).

Usage:
    python3 ac_export.py ~/ac-export --check    counts what would be read (one request per resource)
    python3 ac_export.py ~/ac-export            writes one JSON Lines file per resource; resumes: resources already
                                                written are skipped (--force rewrites them)

Files (one JSON object per line):
    users.jsonl  pipelines.jsonl  stages.jsonl  deals.jsonl  deal-fields.jsonl  deal-field-values.jsonl
    notes.jsonl  lists.jsonl  list-subscriptions.jsonl
"""
import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

PAGE = 100
PAUSE = 0.25
REPO = Path(__file__).resolve().parent.parent

# Custom deal fields never exported (D-121): identity documents, payment ids, network data.
EXCLUDED_FIELD = re.compile(r"document|rilascio|data scadenza|stripe|paypal|\bip\b|user ?agent|balance|livemode|tax_exempt|invoice_prefix|default_source|delinquent", re.I)


def settings():
    url = os.environ.get("AC_API_URL", "").strip().rstrip("/")
    token = os.environ.get("AC_API_TOKEN", "").strip()
    if not url or not token:
        sys.exit("Imposta AC_API_URL e AC_API_TOKEN (Impostazioni > Sviluppatore in ActiveCampaign).")
    parts = urllib.parse.urlparse(url)
    if parts.scheme != "https" or not parts.hostname:
        sys.exit("AC_API_URL deve essere l'indirizzo https dell'account, es. https://<account>.api-us1.com")
    if url.endswith("/api/3"):
        url = url[: -len("/api/3")]
    return url + "/api/3", token


class Api:
    def __init__(self, base, token):
        self.base, self.token = base, token

    def get(self, path, params, missing_ok=False):
        """One GET; waits and retries on 429 (Retry-After) and on temporary errors. missing_ok: None on 404."""
        url = f"{self.base}/{path}?{urllib.parse.urlencode(params)}"
        for attempt in range(6):
            request = urllib.request.Request(url, headers={"Api-Token": self.token, "Accept": "application/json"})
            try:
                with urllib.request.urlopen(request, timeout=60) as response:
                    time.sleep(PAUSE)
                    return json.load(response)
            except urllib.error.HTTPError as e:
                if e.code == 429 or e.code >= 500:
                    wait = int(e.headers.get("Retry-After") or 2 ** attempt)
                    print(f"  risposta {e.code}, riprovo tra {wait} s")
                    time.sleep(wait)
                    continue
                if e.code == 404 and missing_ok:
                    time.sleep(PAUSE)
                    return None
                if e.code in (401, 403):
                    sys.exit(f"Accesso negato ({e.code}) su /{path}: controlla AC_API_TOKEN e i permessi dell'utente.")
                sys.exit(f"Errore {e.code} su /{path}")
            except urllib.error.URLError as e:
                wait = 2 ** attempt
                print(f"  rete non raggiungibile ({e.reason}), riprovo tra {wait} s")
                time.sleep(wait)
        sys.exit(f"Troppi errori su /{path}: rilancia più tardi (le risorse già scritte non si rileggono).")

    def total(self, path, key, params=None):
        data = self.get(path, {**(params or {}), "limit": 1, "offset": 0})
        meta = data.get("meta") or {}
        return int(meta["total"]) if "total" in meta else len(data.get(key, []))

    def pages(self, path, key, params=None):
        """Every item of a list, 100 at a time, until a short page; the same id twice is kept once."""
        seen, offset = set(), 0
        while True:
            items = self.get(path, {**(params or {}), "limit": PAGE, "offset": offset}).get(key, [])
            for item in items:
                if item.get("id") not in seen:
                    seen.add(item.get("id"))
                    yield item
            if len(items) < PAGE:
                return
            offset += PAGE
            if offset % 2000 == 0:
                print(f"  /{path}: {offset}")


def pick(item, fields):
    return {name: item.get(source) for name, source in fields.items()}


def deals(api):
    """Open, won and lost: one pass per status, so none is missed whatever the default filter of the list."""
    for status in ("0", "1", "2"):
        yield from api.pages("deals", "deals", {"filters[status]": status, "stage_entered_at": 1})


RESOURCES = [
    ("users", "users", "users", None,
     {"id": "id", "email": "email", "firstName": "firstName", "lastName": "lastName"}),
    ("pipelines", "dealGroups", "dealGroups", None, {"id": "id", "title": "title"}),
    ("stages", "dealStages", "dealStages", None, {"id": "id", "title": "title", "pipeline": "group", "order": "order"}),
    ("deals", "deals", "deals", deals,
     {"id": "id", "title": "title", "description": "description", "value": "value", "currency": "currency",
      "status": "status", "pipeline": "group", "stage": "stage", "owner": "owner", "contact": "contact",
      "cdate": "cdate", "mdate": "mdate", "edate": "edate", "nextdate": "nextdate", "stageEnteredAt": "stageEnteredAt"}),
    ("deal-fields", "dealCustomFieldMeta", "dealCustomFieldMeta", None,
     {"id": "id", "label": "fieldLabel", "type": "fieldType"}),
    ("deal-field-values", "dealCustomFieldData", "dealCustomFieldData", None,
     {"id": "id", "deal": "dealId", "field": "customFieldId", "value": "fieldValue"}),
    ("notes", "notes", "notes", None,
     {"id": "id", "reltype": "reltype", "relid": "relid", "user": "userid", "cdate": "cdate", "mdate": "mdate", "note": "note"}),
    ("lists", "lists", "lists", None, {"id": "id", "name": "name"}),
    ("list-subscriptions", "contactLists", "contactLists", None,
     {"id": "id", "contact": "contact", "list": "list", "status": "status", "sdate": "sdate", "udate": "udate",
      "unsubreason": "unsubreason"}),
]


def add_missing_pipelines(api, folder):
    """The list of pipelines leaves some out (archived ones): those named by stages or deals are read one by one."""
    path = folder / "pipelines.jsonl"
    if not path.exists():
        return
    known = {str(row["id"]) for row in map(json.loads, path.open(encoding="utf-8"))}
    wanted = set()
    for name in ("stages", "deals"):
        source = folder / f"{name}.jsonl"
        if source.exists():
            wanted |= {str(row.get("pipeline")) for row in map(json.loads, source.open(encoding="utf-8")) if row.get("pipeline")}
    missing = sorted(wanted - known, key=lambda x: int(x) if x.isdigit() else 0)
    if not missing:
        return
    print(f"pipeline non presenti nell'elenco: {len(missing)}, le leggo una per una…")
    with path.open("a", encoding="utf-8") as f:
        for pid in missing:
            data = api.get(f"dealGroups/{pid}", {}, missing_ok=True)
            group = (data or {}).get("dealGroup") or {}
            row = {"id": pid, "title": group.get("title"), "missingFromList": True}
            f.write(json.dumps(row, ensure_ascii=False) + "\n")
            print(f"  {pid}: {'trovata' if group else 'non più esistente'}")


def main():
    parser = argparse.ArgumentParser(description="Esporta da ActiveCampaign, tramite API, i dati collegati ai contatti (sola lettura).")
    parser.add_argument("folder", type=Path, help="cartella di destinazione, fuori dal repository")
    parser.add_argument("--check", action="store_true", help="conta soltanto")
    parser.add_argument("--force", action="store_true", help="riscrive anche i file già completi")
    args = parser.parse_args()

    folder = args.folder.expanduser().resolve()
    if folder == REPO or REPO in folder.parents:
        sys.exit("La cartella deve stare fuori dal repository: i dati contengono informazioni personali.")
    api = Api(*settings())

    if args.check:
        for name, path, key, _, _ in RESOURCES:
            if name == "deals":
                counts = [api.total("deals", "deals", {"filters[status]": s}) for s in ("0", "1", "2")]
                print(f"{name}: aperte {counts[0]}, vinte {counts[1]}, perse {counts[2]}")
            else:
                print(f"{name}: {api.total(path, key)}")
        return

    folder.mkdir(parents=True, exist_ok=True)
    excluded_fields = set()
    for name, path, key, reader, fields in RESOURCES:
        target = folder / f"{name}.jsonl"
        if target.exists() and not args.force:
            print(f"{name}: già presente, salto")
            if name == "deal-fields":
                excluded_fields = {row["id"] for row in map(json.loads, target.open(encoding="utf-8"))
                                   if EXCLUDED_FIELD.search(row.get("label") or "")}
            continue
        print(f"{name}…")
        partial = folder / f"{name}.jsonl.partial"
        count = dropped = 0
        with partial.open("w", encoding="utf-8") as f:
            for item in (reader(api) if reader else api.pages(path, key)):
                row = pick(item, fields)
                if name == "deal-fields" and EXCLUDED_FIELD.search(row.get("label") or ""):
                    excluded_fields.add(row["id"])
                if name == "deal-field-values" and str(row.get("field")) in {str(x) for x in excluded_fields}:
                    dropped += 1
                    continue
                f.write(json.dumps(row, ensure_ascii=False) + "\n")
                count += 1
        partial.replace(target)
        print(f"  {count} righe" + (f" ({dropped} valori esclusi: documenti, pagamenti, IP)" if dropped else ""))

    add_missing_pipelines(api, folder)
    print(f"\nFatto. File in {folder}")
    print("Ricorda: unset AC_API_TOKEN")


if __name__ == "__main__":
    main()
