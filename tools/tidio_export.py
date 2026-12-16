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
    python3 tidio_export.py ~/tidio-export --calibrate  first time: you click a conversation and the menu button,
                                                        the script remembers how to find them
    python3 tidio_export.py ~/tidio-export --check      only shows what the selectors find (nothing is clicked)
    python3 tidio_export.py ~/tidio-export --limit 5    a trial on 5 conversations
    python3 tidio_export.py ~/tidio-export              export of the open list, resumes where it stopped

The list exported is the one open in the panel (e.g. "Conversazioni live > Risolte"): run it once per list.
If Tidio changes its page, run --calibrate again.

With your own Chrome (--attach): Chrome does not allow scripts to connect to your everyday profile, so start a
separate Chrome profile with remote debugging, sign in to Tidio there by hand, then run the script:
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome" --remote-debugging-port=9222 --user-data-dir="$HOME/.consulens/chrome-tidio"
    python3 tidio_export.py ~/tidio-export --attach http://127.0.0.1:9222 --calibrate
Close that Chrome window when the export is done: while it is open with remote debugging, any program on this
computer can control it.
"""
import argparse
import json
import random
import re
import sys
import time
import urllib.request
from pathlib import Path

try:
    from playwright.sync_api import TimeoutError as PlaywrightTimeout
    from playwright.sync_api import sync_playwright
except ImportError:
    sys.exit("Manca Playwright: python3 -m pip install playwright && python3 -m playwright install chromium")

PANEL_URL = "https://www.tidio.com/panel/inbox"
PROFILE = Path.home() / ".consulens" / "tidio-browser"
CALIBRATION = Path.home() / ".consulens" / "tidio-selectors.json"

# Defaults, replaced by the ones saved with --calibrate.
SELECTORS = {
    # One element per conversation in the inbox list (a virtualized list: only the visible ones exist).
    # The conversation list is the one with links to conversations (the details panel has another virtualized list).
    "conversation": "[data-testid='virtuoso-item-list']:has(a[href*='/conversations/']) > div",
    # Button that opens the menu of the open conversation (the one with "Esporta la trascrizione in .CSV").
    "menu": "button[aria-label='Più opzioni'], button[aria-label='More options']",
}
# Given the element clicked by the user, a CSS selector for it ("menu") or for every item of the same list ("conversation").
PICKER_JS = """
(() => {
  const esc = v => CSS.escape(v);
  const path = el => {
    const parts = [];
    for (let e = el; e && e.nodeType === 1 && e !== document.body; e = e.parentElement) {
      if (e.dataset && e.dataset.testid) { parts.unshift(`[data-testid="${esc(e.dataset.testid)}"]`); break; }
      if (e.id && !/\\d{3,}/.test(e.id)) { parts.unshift(`#${esc(e.id)}`); break; }
      const same = Array.from(e.parentElement ? e.parentElement.children : []).filter(c => c.tagName === e.tagName);
      parts.unshift(e.tagName.toLowerCase() + (same.length > 1 ? `:nth-of-type(${same.indexOf(e) + 1})` : ''));
    }
    return parts.join(' > ');
  };
  window.__tidioPicked = null;
  document.addEventListener('click', ev => {
    const t = ev.target;
    // The menu button may not be a real <button>: then the clickable ancestor, or the clicked icon itself.
    const button = t.closest('button, [role="button"], [aria-haspopup], [aria-expanded], [tabindex]') || t.closest('svg')?.parentElement || t;
    let item = t;
    while (item.parentElement && item.parentElement !== document.body) {
      const p = item.parentElement;
      if (Array.from(p.children).filter(c => c.tagName === item.tagName).length >= 3) break;
      item = p;
    }
    let menu = null;
    if (button) {
      if (button.dataset.testid) menu = `[data-testid="${esc(button.dataset.testid)}"]`;
      else if (button.getAttribute('aria-label')) menu = `${button.tagName.toLowerCase()}[aria-label="${esc(button.getAttribute('aria-label'))}"]`;
      else menu = path(button);
    }
    window.__tidioPicked = {
      menu,
      conversation: item.parentElement ? `${path(item.parentElement)} > ${item.tagName.toLowerCase()}` : null,
    };
  }, { capture: true, once: true });

})();
"""

EXPORT_TEXT = re.compile(r"(export transcript|esporta.*trascrizione).*csv", re.IGNORECASE)
VISITOR_ID = re.compile(r"[0-9a-f]{32}")

# Pauses (seconds): slow on purpose.
PAUSE_CLICK = (1.5, 3.0)
PAUSE_CONVERSATION = (4.0, 8.0)


def pick(page, prompt, key):
    """Waits for the user's click and returns the selector for it."""
    page.evaluate(PICKER_JS)
    print(prompt)
    for _ in range(600):
        picked = page.evaluate("window.__tidioPicked")
        if picked and picked.get(key):
            return picked[key]
        time.sleep(0.2)
    sys.exit("Nessun clic ricevuto entro 2 minuti.")


def calibrate(page):
    conversation = pick(page, "Clicca una conversazione dell'elenco (al centro)...", "conversation")
    print(f"  elenco: {page.locator(conversation).count()} conversazioni trovate con {conversation}")
    time.sleep(2)
    menu = pick(page, "Ora clicca il pulsante con i tre puntini in alto a destra della conversazione...", "menu")
    time.sleep(1)
    found = page.get_by_text(EXPORT_TEXT).count() > 0
    print(f"  menu: {menu} (voce di esportazione {'trovata' if found else 'NON trovata'})")
    page.keyboard.press("Escape")
    CALIBRATION.write_text(json.dumps({"conversation": conversation, "menu": menu}, indent=2), encoding="utf-8")
    print(f"Salvato in {CALIBRATION}. Ora prova con --check e poi con --limit 5.")


def finish(context, attached):
    """Never closes your own Chrome: only disconnects from it."""
    if not attached:
        context.close()


def pause(span):
    time.sleep(random.uniform(*span))


def already_saved(out, url):
    match = VISITOR_ID.search(url or "")
    if not match:
        return False
    target = out / f"visitorID={match.group(0)}.csv"
    return target.exists() and target.stat().st_size > 0


def from_downloads(out, url):
    """With your own Chrome a download is sometimes saved by Chrome in Downloads without the script seeing it: it is moved here."""
    match = VISITOR_ID.search(url or "")
    if not match:
        return None
    name = f"visitorID={match.group(0)}.csv"
    found = Path.home() / "Downloads" / name
    return take_from_downloads(out, name)


def take_from_downloads(out, name, seconds=10):
    """Moves a non-empty copy of the file from Downloads into the output folder, replacing an empty one."""
    found = Path.home() / "Downloads" / name
    target = out / name
    for _ in range(seconds):
        if found.exists() and found.stat().st_size > 0:
            if not target.exists() or target.stat().st_size == 0:
                found.replace(target)
            return name
        time.sleep(1)
    return None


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
    if not target.exists() or target.stat().st_size == 0:
        download.save_as(target)
    if target.stat().st_size == 0:
        # With your own Chrome the file Playwright saves can be empty while Chrome
        # writes the full copy in Downloads: take that one.
        if take_from_downloads(out, name, seconds=15) is None:
            target.unlink()
            page.keyboard.press("Escape")
            return None
    page.keyboard.press("Escape")
    return name


def main():
    parser = argparse.ArgumentParser(description="Esporta i CSV delle chat Tidio (D-112).")
    parser.add_argument("out", type=Path, help="cartella dove salvare i CSV (fuori dal repository)")
    parser.add_argument("--attach", metavar="URL", help="usa il tuo Chrome avviato con il debug remoto, es. http://127.0.0.1:9222")
    parser.add_argument("--calibrate", action="store_true", help="insegna allo script dove sono elenco e menu (cliccandoli)")
    parser.add_argument("--check", action="store_true", help="mostra cosa trovano i selettori, senza cliccare")
    parser.add_argument("--limit", type=int, default=0, help="massimo di conversazioni in questa esecuzione")
    args = parser.parse_args()

    out = args.out.expanduser().resolve()
    if (Path.cwd() / ".git").exists() and Path.cwd() in out.parents:
        sys.exit("La cartella di uscita è dentro il repository: scegline una fuori (i CSV contengono dati personali).")
    out.mkdir(parents=True, exist_ok=True)
    PROFILE.mkdir(parents=True, exist_ok=True)
    if CALIBRATION.exists():
        SELECTORS.update(json.loads(CALIBRATION.read_text(encoding="utf-8")))
    log = out / "_esportate.txt"
    done = set(log.read_text(encoding="utf-8").split()) if log.exists() else set()

    with sync_playwright() as p:
        if args.attach:
            # Your own Chrome, started with remote debugging and signed in by you (see the instructions above).
            # Chrome listens on IPv4 only, while "localhost" may resolve to IPv6 (::1) on macOS.
            address = args.attach.replace("://localhost", "://127.0.0.1")
            try:
                # The address of the DevTools socket, read here: Playwright's own lookup is refused on some Macs.
                with urllib.request.urlopen(address.rstrip("/") + "/json/version", timeout=5) as r:
                    socket_url = json.load(r)["webSocketDebuggerUrl"]
                browser = p.chromium.connect_over_cdp(socket_url)
            except Exception:
                sys.exit(f"Nessun Chrome con il debug remoto su {address}: avvialo come spiegato in cima allo script e lascia aperto il suo terminale.")
            context = browser.contexts[0]
            page = next((pg for pg in context.pages if "tidio.com" in pg.url), None)
            if page is None:
                sys.exit("Nessuna scheda di Tidio aperta in quel Chrome: apri il pannello e accedi, poi rilancia.")
            page.bring_to_front()
        else:
            context = p.chromium.launch_persistent_context(str(PROFILE), headless=False, accept_downloads=True)
            page = context.pages[0] if context.pages else context.new_page()
            page.goto(PANEL_URL)
        input("Apri l'elenco delle conversazioni da esportare nella scheda di Tidio, poi premi Invio qui... ")

        if args.calibrate:
            calibrate(page)
            finish(context, args.attach)
            return

        items = page.locator(SELECTORS["conversation"])
        if args.check:
            print(f"Conversazioni trovate nell'elenco visibile: {items.count()}")
            print(f"Pulsante del menu trovato: {page.locator(SELECTORS['menu']).count() > 0} (apri una conversazione prima)")
            print(f"Voce di esportazione visibile ora: {page.get_by_text(EXPORT_TEXT).count() > 0} (apri il menu prima)")
            finish(context, args.attach)
            return

        # The list is virtualized: only the visible rows exist and they are redrawn while scrolling, so rows are taken by their
        # position in the whole list (data-index). Rows that are not conversations (group headers) are hidden or open nothing.
        exported = skipped = failed = 0
        index = 0
        missing = 0
        last_url = page.url
        # The list being exported, e.g. ".../inbox/conversations/solved": Tidio sometimes moves to another folder
        # (an operator's, for instance); the script goes back to it and carries on from the same row.
        match = re.search(r"/inbox/conversations/([^/?#]+)", page.url)
        if not match:
            sys.exit("Apri un elenco di conversazioni (es. Risolte) prima di premere Invio.")
        folder = match.group(1)
        list_url = page.url.split("/inbox/conversations/")[0] + f"/inbox/conversations/{folder}"
        while not (args.limit and exported >= args.limit):
            if f"/inbox/conversations/{folder}" not in page.url:
                print(f"  Tidio ha cambiato elenco: torno a '{folder}' e riprendo dalla riga {index}")
                page.goto(list_url)
                page.wait_for_load_state("domcontentloaded")
                pause(PAUSE_CONVERSATION)
                missing = 0
                continue
            row = page.locator(f"{SELECTORS['conversation']}[data-index='{index}']")
            if row.count() == 0:
                drawn = [int(i) for i in page.locator(SELECTORS["conversation"]).evaluate_all(
                    "rows => rows.map(r => r.dataset.index).filter(i => i !== undefined)")]
                if drawn and min(drawn) > index:
                    # The list has moved past this row (Tidio scrolls it when a conversation opens): go back up to it.
                    scroller = page.locator("[data-testid='virtuoso-scroller']:has(a[href*='/conversations/'])").first
                    at_top = scroller.evaluate(
                        "e => { const top = e.scrollTop <= 0; e.scrollTop = e.scrollTop - e.clientHeight * 0.8; return top; }")
                    pause(PAUSE_CLICK)
                    if at_top:
                        print(f"  righe {index}-{min(drawn) - 1} non raggiungibili: rilancia alla fine per recuperarle")
                        index = min(drawn)
                    continue
                # Scroll the list itself one screen down; Tidio may also load older conversations when the bottom is reached.
                scroller = page.locator("[data-testid='virtuoso-scroller']:has(a[href*='/conversations/'])").first
                at_bottom = scroller.evaluate(
                    "e => { const end = e.scrollTop + e.clientHeight >= e.scrollHeight - 5;"
                    " e.scrollTop = e.scrollTop + e.clientHeight * 0.8; return end; }")
                pause(PAUSE_CLICK)
                missing = missing + 1 if at_bottom else 0
                if missing >= 6:
                    break  # at the bottom and nothing new for a while: end of the list
                continue
            missing = 0
            index += 1
            link = row.locator("a[href*='/conversations/']").first
            href = link.get_attribute("href") if link.count() else None
            if href is None or f"/conversations/{folder}/" not in href:
                continue  # not a conversation (group header)
            if already_saved(out, href):
                skipped += 1  # known from the link: not even opened
                continue
            try:
                row.scroll_into_view_if_needed(timeout=5000)
                if not row.is_visible():
                    continue
                row.click(timeout=10000)
            except PlaywrightTimeout:
                continue
            pause(PAUSE_CLICK)
            if page.url == last_url:
                continue  # not a conversation
            last_url = page.url
            if page.url in done or already_saved(out, page.url):
                skipped += 1
                continue
            try:
                name = export_open_conversation(page, out)
            except PlaywrightTimeout:
                name = from_downloads(out, page.url)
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

        finish(context, args.attach)
    print(f"\nEsportate: {exported}, già presenti: {skipped}, non riuscite: {failed}. Cartella: {out}")


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        sys.exit("\nInterrotta: rilancia lo stesso comando per riprendere.")
    except Exception as error:  # the Tidio tab was reloaded or closed, Chrome was closed...
        if "closed" not in str(error).lower():
            raise
        sys.exit("\nLa scheda di Tidio è stata chiusa o ricaricata: rilancia lo stesso comando per riprendere"
                 " (le conversazioni già esportate vengono saltate).")
