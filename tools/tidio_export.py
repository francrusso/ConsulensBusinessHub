"""Tidio chat export (D-112): saves the CSV transcript of every conversation of the inbox, one at a time.

Uses only the "Export transcript to .CSV" function of the Tidio panel, slowly, with pauses between clicks.
Never calls the panel's internal API. Read the Tidio Terms of Service on automation before running it.

The browser opens visibly with its own profile (outside the repository): sign in to Tidio by hand the first
time, open the inbox with the list of conversations to export, then press Enter in the terminal.
The script never sees or stores the password.

The CSV contain customers' personal data: keep the output folder outside the repository and delete it
once the import into the Hub is verified (SECURITY.md, D-112).

Requirements (Playwright for Python, Apache-2.0, see docs/DEPENDENCIES.md):
    python3 -m pip install playwright
    python3 -m playwright install chromium

Usage:
    python3 tidio_export.py ~/tidio-export              export, resumes where it stopped
    python3 tidio_export.py ~/tidio-export --check      only shows what the selectors find (nothing is clicked)
    python3 tidio_export.py ~/tidio-export --limit 20   at most 20 conversations in this run

The selectors depend on the Tidio panel: if Tidio changes its page they must be updated in SELECTORS.
To find new ones: python3 -m playwright codegen https://www.tidio.com/panel/
"""
import argparse
import hashlib
import random
import re
import sys
import time
from pathlib import Path

try:
    from playwright.sync_api import TimeoutError as PlaywrightTimeout
    from playwright.sync_api import sync_playwright
except ImportError:
    sys.exit("Manca Playwright: python3 -m pip install playwright && python3 -m playwright install chromium")

PANEL_URL = "https://www.tidio.com/panel/inbox"
PROFILE = Path.home() / ".consulens" / "tidio-browser"

# To check with --check on the real panel before the first export.
SELECTORS = {
    # One element per conversation in the inbox list.
    "conversation": "[data-testid*='conversation-list-item'], [data-testid*='conversationListItem'], aside li",
    # Button that opens the menu of the open conversation (the one with "Export transcript to .CSV").
    "menu": "[data-testid*='conversation-options'], [data-testid*='more-options'], button[aria-label*='More' i], button[aria-label*='Altre' i]",
}
EXPORT_TEXT = re.compile(r"(export transcript|esporta.*trascrizione).*csv", re.IGNORECASE)
VISITOR_ID = re.compile(r"[0-9a-f]{32}")

# Pauses (seconds): slow on purpose.
PAUSE_CLICK = (1.5, 3.0)
PAUSE_CONVERSATION = (4.0, 8.0)


def pause(span):
    time.sleep(random.uniform(*span))


def key_of(item):
    """Identity of a list item, to never handle it twice in a run (the list is redrawn while scrolling)."""
    text = item.inner_text(timeout=5000)
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def already_saved(out, url):
    match = VISITOR_ID.search(url or "")
    return bool(match) and (out / f"visitorID={match.group(0)}.csv").exists()


def export_open_conversation(page, out):
    """Opens the menu of the open conversation and saves its CSV. Returns the file name, or None if not possible."""
    page.locator(SELECTORS["menu"]).first.click(timeout=10000)
    pause(PAUSE_CLICK)
    entry = page.get_by_text(EXPORT_TEXT).first
    with page.expect_download(timeout=60000) as download_info:
        entry.click(timeout=10000)
    download = download_info.value
    name = download.suggested_filename
    if not name.lower().endswith(".csv"):
        download.cancel()
        return None
    target = out / name
    if not target.exists():
        download.save_as(target)
    page.keyboard.press("Escape")
    return name


def main():
    parser = argparse.ArgumentParser(description="Esporta i CSV delle chat Tidio (D-112).")
    parser.add_argument("out", type=Path, help="cartella dove salvare i CSV (fuori dal repository)")
    parser.add_argument("--check", action="store_true", help="mostra cosa trovano i selettori, senza cliccare")
    parser.add_argument("--limit", type=int, default=0, help="massimo di conversazioni in questa esecuzione")
    args = parser.parse_args()

    out = args.out.expanduser().resolve()
    if (Path.cwd() / ".git").exists() and Path.cwd() in out.parents:
        sys.exit("La cartella di uscita è dentro il repository: scegline una fuori (i CSV contengono dati personali).")
    out.mkdir(parents=True, exist_ok=True)
    PROFILE.mkdir(parents=True, exist_ok=True)
    log = out / "_esportate.txt"
    done = set(log.read_text(encoding="utf-8").split()) if log.exists() else set()

    with sync_playwright() as p:
        context = p.chromium.launch_persistent_context(str(PROFILE), headless=False, accept_downloads=True)
        page = context.pages[0] if context.pages else context.new_page()
        page.goto(PANEL_URL)
        input("Accedi a Tidio se serve, apri l'elenco delle conversazioni da esportare, poi premi Invio qui... ")

        items = page.locator(SELECTORS["conversation"])
        if args.check:
            print(f"Conversazioni trovate nell'elenco visibile: {items.count()}")
            print(f"Pulsante del menu trovato: {page.locator(SELECTORS['menu']).count() > 0} (apri una conversazione prima)")
            print(f"Voce di esportazione visibile ora: {page.get_by_text(EXPORT_TEXT).count() > 0} (apri il menu prima)")
            context.close()
            return

        exported = skipped = failed = 0
        seen = set()
        idle_scrolls = 0
        while idle_scrolls < 3 and not (args.limit and exported >= args.limit):
            new_in_view = False
            for i in range(items.count()):
                if args.limit and exported >= args.limit:
                    break
                item = items.nth(i)
                try:
                    key = key_of(item)
                except PlaywrightTimeout:
                    continue
                if key in seen:
                    continue
                seen.add(key)
                new_in_view = True
                item.scroll_into_view_if_needed()
                item.click()
                pause(PAUSE_CLICK)
                if page.url in done or already_saved(out, page.url):
                    skipped += 1
                    continue
                try:
                    name = export_open_conversation(page, out)
                except PlaywrightTimeout:
                    name = None
                if name is None:
                    failed += 1
                    print(f"  non esportata: {page.url}")
                    page.keyboard.press("Escape")
                else:
                    exported += 1
                    done.add(page.url)
                    with log.open("a", encoding="utf-8") as f:
                        f.write(page.url + "\n")
                    print(f"  {exported}: {name}")
                pause(PAUSE_CONVERSATION)
            if not new_in_view:
                idle_scrolls += 1
            else:
                idle_scrolls = 0
            if items.count():
                items.last.scroll_into_view_if_needed()  # loads the next conversations
                pause(PAUSE_CLICK)

        context.close()
    print(f"\nEsportate: {exported}, già presenti: {skipped}, non riuscite: {failed}. Cartella: {out}")


if __name__ == "__main__":
    main()
