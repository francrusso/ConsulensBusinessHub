"""ClickUp export through the API v2 (D-045, D-134): everything, open and closed, for the Hub import.

Reads workspaces and members, spaces, folders, lists, custom fields, tasks and subtasks (archived and closed too),
comments with their replies, attachment details (not the files), time entries and goals. Read only: nothing is changed
in ClickUp. Chat (the ClickUp Chat app) is not exported.

The token is read from an environment variable, never from the command line or a file in the repository:
    export CLICKUP_API_TOKEN="pk_..."     (ClickUp > avatar > Impostazioni > App > API Token)
Unset it when done (unset CLICKUP_API_TOKEN). The token sees what its user sees: use an account that is a member of
every space, otherwise private spaces and lists are missing.

The files can contain customers' personal data (emails in task titles, D-047): keep the output folder outside the
repository and delete it once the import into the Hub is verified (SECURITY.md).

Only the Python standard library is used. At most ~90 requests per minute (the plan limit is 100).

Usage:
    python3 clickup_export.py ~/clickup-export --check    counts spaces, folders, lists and tasks
    python3 clickup_export.py ~/clickup-export            writes one JSON Lines file per resource; resumes: resources
                                                          already written are skipped (--force rewrites them), and the
                                                          per-task pass goes on from the last task done

Files (one JSON object per line, as returned by ClickUp plus the ids of the containers):
    workspaces.jsonl  members.jsonl  spaces.jsonl  folders.jsonl  lists.jsonl  fields.jsonl  tasks.jsonl
    comments.jsonl  attachments.jsonl  time-entries.jsonl  goals.jsonl
"""
import argparse
import datetime
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

BASE = "https://api.clickup.com/api/v2"
PAUSE = 0.67
REPO = Path(__file__).resolve().parent.parent


def token():
    value = os.environ.get("CLICKUP_API_TOKEN", "").strip()
    if not value:
        sys.exit("Imposta CLICKUP_API_TOKEN (ClickUp > Impostazioni > App > API Token).")
    return value


class Api:
    def __init__(self, key):
        self.key = key

    def get(self, path, params=None, missing_ok=False):
        """One GET; waits and retries on 429 (until X-RateLimit-Reset) and on temporary errors."""
        query = urllib.parse.urlencode(params or {}, doseq=True)
        url = f"{BASE}/{path}" + (f"?{query}" if query else "")
        for attempt in range(6):
            request = urllib.request.Request(url, headers={"Authorization": self.key, "Accept": "application/json"})
            try:
                with urllib.request.urlopen(request, timeout=60) as response:
                    time.sleep(PAUSE)
                    return json.load(response)
            except urllib.error.HTTPError as e:
                if e.code == 429:
                    reset = e.headers.get("X-RateLimit-Reset")
                    wait = max(1, int(reset) - int(time.time()) + 1) if reset and reset.isdigit() else 30
                    print(f"  limite di richieste raggiunto, riprendo tra {wait} s")
                    time.sleep(min(wait, 120))
                    continue
                if e.code >= 500:
                    wait = 2 ** attempt
                    print(f"  risposta {e.code}, riprovo tra {wait} s")
                    time.sleep(wait)
                    continue
                if e.code == 404 and missing_ok:
                    time.sleep(PAUSE)
                    return None
                if e.code in (401, 403) and missing_ok:
                    print(f"  accesso negato su /{path}, salto")
                    time.sleep(PAUSE)
                    return None
                if e.code in (401, 403):
                    sys.exit(f"Accesso negato ({e.code}) su /{path}: controlla CLICKUP_API_TOKEN.")
                sys.exit(f"Errore {e.code} su /{path}")
            except urllib.error.URLError as e:
                wait = 2 ** attempt
                print(f"  rete non raggiungibile ({e.reason}), riprovo tra {wait} s")
                time.sleep(wait)
        sys.exit(f"Troppi errori su /{path}: rilancia più tardi (le risorse già scritte non si rileggono).")


def read(folder, name):
    path = folder / f"{name}.jsonl"
    return [json.loads(line) for line in path.open(encoding="utf-8")] if path.exists() else []


def both(api, path, key, params=None):
    """Active and archived items of a container, each id once."""
    seen = set()
    for archived in ("false", "true"):
        data = api.get(path, {**(params or {}), "archived": archived}, missing_ok=True) or {}
        for item in data.get(key, []):
            if item.get("id") not in seen:
                seen.add(item.get("id"))
                yield item


# ------------------------------------------------------------------ structure

def workspaces(api, folder):
    for team in api.get("team").get("teams", []):
        yield {k: v for k, v in team.items() if k != "members"}


def members(api, folder):
    for team in api.get("team").get("teams", []):
        for m in team.get("members", []):
            user = m.get("user") or {}
            yield {"workspace": team["id"], "id": user.get("id"), "username": user.get("username"), "email": user.get("email"),
                   "role": user.get("role"), "initials": user.get("initials")}


def spaces(api, folder):
    for ws in read(folder, "workspaces"):
        for space in both(api, f"team/{ws['id']}/space", "spaces"):
            yield {**space, "_workspace": ws["id"]}


def folders(api, folder):
    for space in read(folder, "spaces"):
        for f in both(api, f"space/{space['id']}/folder", "folders"):
            yield {**{k: v for k, v in f.items() if k != "lists"}, "_space": space["id"]}


def lists(api, folder):
    for space in read(folder, "spaces"):
        for item in both(api, f"space/{space['id']}/list", "lists"):
            yield {**item, "_space": space["id"], "_folder": None}
    for f in read(folder, "folders"):
        for item in both(api, f"folder/{f['id']}/list", "lists"):
            yield {**item, "_space": f["_space"], "_folder": f["id"]}


def fields(api, folder):
    seen = set()
    for item in read(folder, "lists"):
        for field in (api.get(f"list/{item['id']}/field", missing_ok=True) or {}).get("fields", []):
            if field.get("id") not in seen:
                seen.add(field.get("id"))
                yield {**field, "_firstList": item["id"]}


def list_tasks(api, list_id):
    """Every task of a list, open, closed and archived, with subtasks; 100 per page until last_page."""
    for archived in ("false", "true"):
        page = 0
        while True:
            data = api.get(f"list/{list_id}/task", {"archived": archived, "include_closed": "true", "subtasks": "true",
                                                    "include_markdown_description": "true", "page": page}, missing_ok=True) or {}
            yield from data.get("tasks", [])
            if data.get("last_page", True) or not data.get("tasks"):
                break
            page += 1


def tasks(api, folder):
    seen = set()
    for n, item in enumerate(read(folder, "lists"), 1):
        for task in list_tasks(api, item["id"]):
            if task.get("id") not in seen:
                seen.add(task.get("id"))
                yield task
        if n % 20 == 0:
            print(f"  liste lette: {n}, attività: {len(seen)}")


def time_entries(api, folder):
    """All entries of every member, one year at a time (without assignee ClickUp returns only the token owner's)."""
    now = int(time.time() * 1000)
    seen = set()
    by_ws = {}
    for m in read(folder, "members"):
        if m.get("id"):
            by_ws.setdefault(m["workspace"], []).append(str(m["id"]))
    for ws, ids in by_ws.items():
        year = 2017
        while True:
            start = int(datetime.datetime(year, 1, 1, tzinfo=datetime.timezone.utc).timestamp() * 1000)
            if start > now:
                break
            end = min(int(datetime.datetime(year + 1, 1, 1, tzinfo=datetime.timezone.utc).timestamp() * 1000) - 1, now)
            for chunk in range(0, len(ids), 50):
                data = api.get(f"team/{ws}/time_entries", {"start_date": start, "end_date": end,
                                                           "assignee": ",".join(ids[chunk:chunk + 50])}, missing_ok=True) or {}
                for entry in data.get("data", []):
                    if entry.get("id") not in seen:
                        seen.add(entry.get("id"))
                        yield {**entry, "_workspace": ws}
            year += 1


def goals(api, folder):
    for ws in read(folder, "workspaces"):
        data = api.get(f"team/{ws['id']}/goal", {"include_completed": "true"}, missing_ok=True) or {}
        for g in data.get("goals", []):
            detail = (api.get(f"goal/{g['id']}", missing_ok=True) or {}).get("goal") or g
            yield {**detail, "_workspace": ws["id"]}


RESOURCES = [
    ("workspaces", workspaces), ("members", members), ("spaces", spaces), ("folders", folders), ("lists", lists),
    ("fields", fields), ("tasks", tasks), ("time-entries", time_entries), ("goals", goals),
]


# ------------------------------------------------------------------ per task: comments and attachments

def task_comments(api, task_id):
    """All comments of a task (25 per call, newest first: older pages with start/start_id) and their replies."""
    seen, params = set(), {}
    while True:
        batch = (api.get(f"task/{task_id}/comment", params, missing_ok=True) or {}).get("comments", [])
        fresh = [c for c in batch if c.get("id") not in seen]
        for c in fresh:
            seen.add(c.get("id"))
            yield {**c, "_task": task_id, "_parent": None}
            if int(c.get("reply_count") or 0) > 0:
                for r in (api.get(f"comment/{c['id']}/reply", missing_ok=True) or {}).get("comments", []):
                    yield {**r, "_task": task_id, "_parent": c["id"]}
        if len(batch) < 25 or not fresh:
            return
        oldest = batch[-1]
        params = {"start": oldest.get("date"), "start_id": oldest.get("id")}


def per_task(api, folder, force):
    """Comments and attachment details, task by task; resumes from the tasks already done."""
    targets = {name: folder / f"{name}.jsonl" for name in ("comments", "attachments")}
    if all(p.exists() for p in targets.values()) and not force:
        print("commenti e allegati: già presenti, salto")
        return
    progress = folder / "per-task.progress"
    done = set() if force or not progress.exists() else set(progress.read_text(encoding="utf-8").split())
    partial = {name: folder / f"{name}.jsonl.partial" for name in targets}
    if force or not done:
        for p in partial.values():
            p.write_text("", encoding="utf-8")
    all_tasks = read(folder, "tasks")
    print(f"commenti e allegati di {len(all_tasks)} attività" + (f" (già fatte {len(done)})" if done else "") + "…")
    with partial["comments"].open("a", encoding="utf-8") as fc, partial["attachments"].open("a", encoding="utf-8") as fa, \
            progress.open("a", encoding="utf-8") as fp:
        for n, task in enumerate(all_tasks, 1):
            tid = task["id"]
            if tid in done:
                continue
            for c in task_comments(api, tid):
                fc.write(json.dumps(c, ensure_ascii=False) + "\n")
            detail = api.get(f"task/{tid}", missing_ok=True) or {}
            for a in detail.get("attachments") or []:
                fa.write(json.dumps({**a, "_task": tid}, ensure_ascii=False) + "\n")
            fc.flush()
            fa.flush()
            fp.write(tid + "\n")
            fp.flush()
            if n % 50 == 0:
                print(f"  {n}/{len(all_tasks)}")
    for name, p in partial.items():
        p.replace(targets[name])
    progress.unlink()
    for name, p in targets.items():
        print(f"  {name}: {sum(1 for _ in p.open(encoding='utf-8'))} righe")


def check(api):
    teams = api.get("team").get("teams", [])
    for team in teams:
        print(f"workspace {team.get('name')!r}: {len(team.get('members', []))} membri")
        sp = list(both(api, f"team/{team['id']}/space", "spaces"))
        print(f"  spazi: {len(sp)}")
        n_folders = n_lists = n_tasks = 0
        for space in sp:
            fs = list(both(api, f"space/{space['id']}/folder", "folders"))
            ls = list(both(api, f"space/{space['id']}/list", "lists")) + [x for f in fs for x in both(api, f"folder/{f['id']}/list", "lists")]
            n_folders += len(fs)
            n_lists += len(ls)
            n_tasks += len({t.get("id") for item in ls for t in list_tasks(api, item["id"])})
        print(f"  cartelle: {n_folders}, liste: {n_lists}, attività (con sotto-attività, anche chiuse): {n_tasks}")
        minutes = max(1, round(n_tasks * 2.3 * PAUSE / 60))
        print(f"  tempo stimato dell'esportazione completa: circa {minutes} minuti")


def main():
    parser = argparse.ArgumentParser(description="Esporta tutto da ClickUp tramite API (sola lettura).")
    parser.add_argument("folder", type=Path, help="cartella di destinazione, fuori dal repository")
    parser.add_argument("--check", action="store_true", help="conta soltanto")
    parser.add_argument("--force", action="store_true", help="riscrive anche i file già completi")
    args = parser.parse_args()

    folder = args.folder.expanduser().resolve()
    if folder == REPO or REPO in folder.parents:
        sys.exit("La cartella deve stare fuori dal repository: i dati possono contenere informazioni personali.")
    api = Api(token())

    if args.check:
        check(api)
        return

    folder.mkdir(parents=True, exist_ok=True)
    for name, reader in RESOURCES:
        target = folder / f"{name}.jsonl"
        if target.exists() and not args.force:
            print(f"{name}: già presente, salto")
            continue
        print(f"{name}…")
        partial = folder / f"{name}.jsonl.partial"
        count = 0
        with partial.open("w", encoding="utf-8") as f:
            for row in reader(api, folder):
                f.write(json.dumps(row, ensure_ascii=False) + "\n")
                count += 1
        partial.replace(target)
        print(f"  {count} righe")

    per_task(api, folder, args.force)
    print(f"\nFatto. File in {folder}")
    print("Ricorda: unset CLICKUP_API_TOKEN")


if __name__ == "__main__":
    main()
