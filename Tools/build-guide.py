"""Erzeugt Documentation/Server-Anleitung.pdf aus Server-Anleitung.html und .css.

Braucht Google Chrome und pypdf (pip install pypdf). Chrome druckt zweimal: Der erste Lauf liefert die Seitenzahlen
der Ueberschriften, der zweite setzt sie ins Inhaltsverzeichnis ein.
"""
import html, os, pathlib, re, shutil, subprocess, sys, tempfile
from pypdf import PdfReader

ROOT = pathlib.Path(__file__).resolve().parent.parent
SOURCE = ROOT / "Documentation/Server-Anleitung.html"
TARGET = SOURCE.with_suffix(".pdf")
MAX_COMMAND = 92  # laengere Zeilen ragen aus dem Kasten


def find_chrome():
    places = [os.environ.get("CHROME"), shutil.which("google-chrome"), shutil.which("chromium")]
    places += [os.path.join(os.environ[v], "Google/Chrome/Application/chrome.exe") for v in ("ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA") if v in os.environ]
    return next((p for p in places if p and os.path.exists(p)), None) or sys.exit("Chrome nicht gefunden. Pfad in der Umgebungsvariable CHROME angeben.")


def contents(headings, pages):
    rows = [f'<li class="{"main" if level == "2" else "sub"}"><a href="#{id}" data-page="{pages.get(id, "")}"><span>{title}</span><i></i></a></li>'
            for level, id, title in headings]
    return "<ol>" + "".join(rows) + "</ol>"


def heading_pages(pdf):
    """Seite je Sprungziel; Chrome legt fuer jeden Verweis im Inhaltsverzeichnis ein benanntes Ziel an."""
    return {name.lstrip("/"): pdf.get_destination_page_number(d) + 1 for name, d in pdf.named_destinations.items()}


def main():
    text = SOURCE.read_text(encoding="utf-8")
    headings = re.findall(r'<h([23])[^>]* id="([^"]+)"[^>]*>(.*?)</h\1>', text)
    for block in re.findall(r"<pre[^>]*>(.*?)</pre>", text, re.S):
        for line in html.unescape(re.sub(r"<[^>]+>", "", block)).split("\n"):
            if len(line) > MAX_COMMAND: sys.exit(f"Zeile zu lang ({len(line)}): {line}")

    # Chrome trennt sonst mitten in Angaben wie --force-recreate.
    text = re.sub(r"<code>(.*?)</code>", lambda m: "<code>" + re.sub(r"[^\s<>]*-[^\s<>]*", r"<span>\g<0></span>", m[1]) + "</code>", text)
    chrome, pages = find_chrome(), {}
    # Die Zwischendatei liegt neben der Quelle, damit relative Pfade zu Stil und Schriften stimmen.
    page = SOURCE.with_name("Server-Anleitung.tmp.html")
    cache = ROOT / ".cache/temp"; cache.mkdir(parents=True, exist_ok=True)
    try:
        with tempfile.TemporaryDirectory(dir=cache, ignore_cleanup_errors=True) as work:
            draft = pathlib.Path(work) / "guide.pdf"
            for _ in range(2):
                page.write_text(text.replace("<!-- INHALT -->", contents(headings, pages)), encoding="utf-8")
                subprocess.run([chrome, "--headless=new", "--disable-gpu", f"--user-data-dir={work}/profile", "--no-first-run", "--no-pdf-header-footer",
                                "--generate-pdf-document-outline", f"--print-to-pdf={draft}", page.as_uri()], check=True, timeout=180, stderr=subprocess.DEVNULL)
                pages = heading_pages(PdfReader(draft))
            missing = [id for _, id, _ in headings if id not in pages]
            if missing: sys.exit(f"Ohne Seitenzahl: {missing}")
            count = len(PdfReader(draft).pages)
            shutil.copyfile(draft, TARGET)
    finally:
        page.unlink(missing_ok=True)
    print(f"{TARGET.relative_to(ROOT)}: {count} Seiten")


main()
