"""Optional Chromium rendering probe. Developer dependencies: playwright and Pillow.

Serve the packaged popup entirely through a Playwright route. This exercises the
real HTML, CSS and JS with a disposable in-memory profile, never a user's files.
"""
import argparse
import os
import re
import tempfile
from io import BytesIO
from math import floor, ceil
from pathlib import Path
from urllib.parse import urlparse

from PIL import Image
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
EXTENSION_ID = "iedbmkchlbjjabmopniipnffmdjdpmmn"
POPUP_WIDTH = 360
MOCK = r"""
const items = Array.from({length:25}, (_,id) => {
  const name = ['Storyboard.webp', 'Эскиз 👩‍🎨.psd', 'Final cut 4.mov', 'Archive.zip'][id] ||
    'Campaign ' + id + ' - presentation with a deliberately long name.pdf';
  return {id, name, path:'D:\\Art\\' + name, completedUtc:'2026-03-19T10:00:00Z'};
});
window.profile = {enabled:true, recentPreview:items, maxItems:200, syncedCount:117, syncIntervalMinutes:5,
                  lastSync:items[0].completedUtc, status:'Connected · 117 files synced'};
window.syncCalls = 0;
window.chrome = window.chrome || {};
chrome.storage = {local:{get:async () => structuredClone(profile), set: async p => {
    Object.assign(profile,p);
    if(!profile.enabled) profile.status = "Paused · local list cleared";
    window.update({enabled:{}},'local');
}}, onChanged:{addListener:fn => window.update = fn}};
chrome.downloads = {show:async id => window.shown = id};
chrome.runtime = {sendMessage:async () => {
    window.syncCalls++;
    return new Promise(resolve => window.finishSync = () => resolve({ok:true}));
}};
Object.defineProperty(navigator,'clipboard',{value:{writeText:async text => window.copied=text}});
"""


def exercise(browser, source, output, theme, width):
    errors = []
    page = browser.new_page(viewport={"width": width, "height": 590}, color_scheme=theme,
                            reduced_motion="reduce", timezone_id="UTC", locale="en-US")
    page.on("pageerror", lambda error: errors.append(str(error)))
    page.set_default_timeout(4000)
    page.add_init_script(MOCK)
    files = {f.name: f for f in source.iterdir() if f.is_file()}

    def serve(route):
        url = urlparse(route.request.url)
        path = files.get(url.path.lstrip("/"))
        if url.hostname != "clipdrop.test" or path is None:
            route.abort()
        else:
            mime = {".mjs": "text/javascript", ".css": "text/css", ".html": "text/html"}[path.suffix]
            route.fulfill(body=path.read_bytes(), content_type=mime + "; charset=utf-8")

    def capture(name):
        target = output / f"popup-{theme}-{width}-{name}.png"
        assert not errors, errors
        assert page.evaluate("""() => document.documentElement.scrollWidth <= innerWidth &&
            document.body.scrollWidth <= document.body.clientWidth && !document.getAnimations().length"""), name
        page.screenshot(path=str(target))
        with Image.open(BytesIO(target.read_bytes())) as image:
            # Verify chroma on the required, text-labelled roles independently.
            # Every pixel of the surrounding chrome must still be achromatic.
            pixels = image.convert("RGB")
            bounds = page.eval_on_selector_all(".badge-dot,.format-pill", """els =>
                els.map(el => {
                    const r = el.getBoundingClientRect();
                    return [r.left, r.top, r.right, r.bottom];
                })""")
            role_pixels = 0
            for x1, y1, x2, y2 in bounds:
                box = (floor(x1), floor(y1), ceil(x2), ceil(y2))
                palette = pixels.crop(box).getcolors(width * 590)
                role_pixels += sum(n for n, (r, g, b) in palette if r != g or g != b)
                pixels.paste((0, 0, 0), box)
            colors = pixels.getcolors(width * 590)
            count = sum(n for n, (r, g, b) in colors if r != g or g != b)
            assert len(colors) > 10 and count == 0, (target.name, count)
            if name in {"connected", "filtered"}:
                assert role_pixels > 100, (name, role_pixels)
            print("PASS", target.name, "non-gray chrome pixels", count, "semantic color pixels", role_pixels)

    try:
        page.route("**/*", serve)
        page.goto("https://clipdrop.test/popup.html")
        page.wait_for_selector(".recent-item")
        assert page.evaluate("getComputedStyle(document.documentElement).width") == f"{width}px", width
        assert page.inner_text("#recentCount") == "Latest 25 of 117"
        assert page.locator('.recent-item[tabindex="0"]').count() == 1
        assert page.locator('.recent-item button[tabindex="0"]').count() == 2
        capture("connected")
        assert page.inner_text(".recent-item:first-child .format-pill") == "WebP"
        assert not page.is_checked("#siteOptIn")
        page.click("#prefsDetails summary")
        page.check("#siteOptIn")
        page.wait_for_function("profile.siteSince > 0 && !document.querySelector('#siteOptIn').disabled")
        page.click("#copyPrefs")
        page.wait_for_function("window.copied?.includes('ClipDrop.ChromeCompanion')")
        assert "siteSince" not in page.evaluate("window.copied")
        page.uncheck("#siteOptIn")
        page.wait_for_function("profile.siteSince === 0")
        page.click("#prefsDetails summary")
        page.evaluate("document.body.scrollTop=0")
        page.focus("#sync")
        page.keyboard.press("Control+f")
        assert page.evaluate("document.activeElement.id") == "recentFilter"
        page.keyboard.insert_text("эСКИЗ")
        assert page.inner_text("#recentCount") == "1 / 25 recent"
        page.keyboard.press("ArrowDown")
        page.keyboard.press("Enter")
        assert page.evaluate("window.copied") == "D:\\Art\\Эскиз 👩‍🎨.psd"
        page.keyboard.press("Shift+Enter")
        assert page.evaluate("window.shown") == 1
        capture("filtered")
        page.keyboard.press("Escape")
        assert page.input_value("#recentFilter") == ""
        page.keyboard.press("ArrowDown")
        page.keyboard.press("End")
        page.keyboard.press("Tab")
        assert page.evaluate("document.activeElement.className") == "show-path"
        page.evaluate("profile.recentPreview.reverse(); update({recentPreview:{}},'local')")
        page.wait_for_function("document.activeElement.closest('.recent-item')?.title === profile.recentPreview[0].path")
        assert page.evaluate("document.activeElement.className") == "show-path"
        assert page.locator('.recent-item[tabindex="0"]').count() == 1
        page.evaluate("document.querySelector('#sync').focus(); document.querySelector('#sync').click(); document.querySelector('#sync').click()")
        assert page.evaluate("syncCalls === 1 && document.activeElement.id === 'sync'")
        assert page.get_attribute("#sync", "aria-busy") == "true"
        page.evaluate("finishSync()")
        page.wait_for_function("!document.querySelector('#sync').hasAttribute('aria-busy')")
        page.keyboard.press("Control+Shift+v")
        assert page.evaluate("document.activeElement.id") == "jsonBox"
        page.fill("#jsonBox", "invalid private text")
        assert page.is_disabled("#applyJson") and page.is_disabled("#applyJsonDefault")
        assert page.get_attribute("#jsonBox", "aria-invalid") == "true"
        capture("review")
        page.keyboard.press("Escape")
        assert page.evaluate("document.activeElement.id") == "importPrefs"
        page.locator("#maxItemsInput").fill("0")
        page.press("#maxItemsInput", "Enter")
        assert page.get_attribute("#maxItemsInput", "aria-invalid") == "true"
        page.press("#maxItemsInput", "Escape")
        assert page.input_value("#maxItemsInput") == "200"
        page.evaluate("document.body.scrollTop = document.body.scrollHeight")
        capture("preferences")
        page.evaluate("document.querySelector('#prefsDetails').open=false;document.body.scrollTop=0")
        section = page.locator(".recent-section")
        full_height = section.bounding_box()["height"]
        page.fill("#recentFilter", "missing")
        assert page.locator(".recent-item").count() == 0 and page.is_visible("#recentEmpty")
        assert abs(section.bounding_box()["height"] - full_height) < 1
        catalog = page.evaluate("({recentPreview:profile.recentPreview, syncedCount:profile.syncedCount})")
        page.evaluate("profile.recentPreview=[]; profile.syncedCount=0; update({recentPreview:{}},'local')")
        page.wait_for_selector("#recentFilter", state="hidden")
        assert section.evaluate("element => element.style.minHeight") == ""
        assert section.bounding_box()["height"] < full_height
        assert page.evaluate("document.activeElement.id") == "enabled"
        page.evaluate("saved => { Object.assign(profile, saved); update({recentPreview:{}},'local'); }", catalog)
        page.wait_for_selector("#recentFilter")
        page.locator(".switch-row").click()
        page.wait_for_function("document.querySelector('#status').textContent.includes('cleared')")
        assert page.input_value("#recentFilter") == "" and not page.is_visible("#recentFilter")
        assert page.locator(".recent-item").count() == 0
        capture("paused")
        page.emulate_media(forced_colors="active")
        assert page.evaluate("getComputedStyle(document.querySelector('.switch-track')).borderStyle === 'solid'")
    finally:
        page.close()


def is_branded_chrome(path_str: str) -> bool:
    norm = path_str.replace("\\", "/").lower()
    return (
        "/google/chrome/" in norm
        or norm.endswith("/google-chrome")
        or norm.endswith("/google-chrome-stable")
        or "/applications/google chrome.app/" in norm
    )


def find_chromium(pw, explicit=None, allow_branded=False) -> str:
    if explicit:
        candidate = Path(explicit)
        if not candidate.is_file():
            raise FileNotFoundError(f"--browser does not exist: {explicit}")
        if allow_branded or not is_branded_chrome(str(candidate)):
            return str(candidate)

    for env_key in ("CHROMIUM_PATH", "CHROME_BIN"):
        raw = os.environ.get(env_key, "").strip()
        if raw:
            candidate = Path(raw)
            if not candidate.is_file():
                raise FileNotFoundError(f"{env_key} does not exist: {raw}")
            if not allow_branded and is_branded_chrome(str(candidate)):
                raise RuntimeError(f"Refusing branded Chrome ({raw}) for MV3 --load-extension; use bundled Playwright Chromium.")
            return str(candidate)

    roots = []
    browsers_env = os.environ.get("PLAYWRIGHT_BROWSERS_PATH", "").strip()
    if browsers_env and browsers_env != "0":
        roots.append(Path(browsers_env))
    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        roots.append(Path(local_app_data) / "ms-playwright")
    home = Path.home()
    roots.extend([
        home / ".cache" / "ms-playwright",
        home / "Library" / "Caches" / "ms-playwright",
    ])

    rel_bins = (
        "chrome-win64/chrome.exe",
        "chrome-win/chrome.exe",
        "chrome-linux64/chrome",
        "chrome-linux/chrome",
        "chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing",
        "chrome-mac-arm64/Chromium.app/Contents/MacOS/Chromium",
        "chrome-mac/Chromium.app/Contents/MacOS/Chromium",
    )
    matches = []
    for base in roots:
        if not base.is_dir():
            continue
        for entry in base.iterdir():
            m = re.fullmatch(r"chromium-(\d+)", entry.name)
            if not m:
                continue
            rev = int(m.group(1))
            for rel in rel_bins:
                bin_path = entry / rel
                if bin_path.is_file() and (allow_branded or not is_branded_chrome(str(bin_path))):
                    matches.append((rev, str(bin_path)))
    if matches:
        matches.sort(key=lambda item: item[0])
        return matches[-1][1]

    fallback = pw.chromium.executable_path
    if fallback and os.path.isfile(fallback) and (allow_branded or not is_branded_chrome(fallback)):
        return fallback

    raise FileNotFoundError(
        "Bundled Playwright Chromium not found under ms-playwright/chromium-*; "
        "set CHROMIUM_PATH or install with `python -m playwright install chromium`."
    )


def measure_popup_geometry(page) -> dict:
    return page.evaluate("""() => {
        const htmlStyle = getComputedStyle(document.documentElement);
        const bodyStyle = getComputedStyle(document.body);
        const htmlRect = document.documentElement.getBoundingClientRect();
        const bodyRect = document.body.getBoundingClientRect();
        return {
            protocol: location.protocol,
            innerW: window.innerWidth,
            innerH: window.innerHeight,
            htmlComputedW: htmlStyle.width,
            bodyComputedW: bodyStyle.width,
            htmlRectW: Math.round(htmlRect.width),
            bodyRectW: Math.round(bodyRect.width),
            scrollWidth: document.documentElement.scrollWidth,
            bodyScrollWidth: document.body.scrollWidth,
            bodyClientWidth: document.body.clientWidth,
            inlineWidth: document.documentElement.style.width,
        };
    }""")


def exercise_mv3_autoresize(pw, chromium_exe: str, source: Path):
    errors = []
    ext_dir = str(source.resolve())
    with tempfile.TemporaryDirectory(prefix="clipdrop-mv3-") as profile:
        ctx = pw.chromium.launch_persistent_context(
            profile,
            executable_path=chromium_exe,
            headless=True,
            args=[
                f"--disable-extensions-except={ext_dir}",
                f"--load-extension={ext_dir}",
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-background-networking",
                "--disable-lcd-text",
            ],
        )
        ctx.set_default_timeout(15000)
        ctx.on("weberror", lambda err: errors.append(f"weberror: {err.error}"))
        try:
            sw = next((w for w in ctx.service_workers if EXTENSION_ID in w.url), None)
            if sw is None:
                sw = ctx.wait_for_event("serviceworker", predicate=lambda w: EXTENSION_ID in w.url)
            popup_url = sw.url.rsplit("/", 1)[0] + "/popup.html"

            def open_ext_popup(w: int, h: int):
                page = ctx.new_page()
                page.on("pageerror", lambda err: errors.append(f"pageerror: {err}"))
                page.on("console", lambda msg: errors.append(f"console.error: {msg.text}") if msg.type == "error" else None)
                page.set_viewport_size({"width": w, "height": h})
                page.goto(popup_url, wait_until="load")
                page.wait_for_selector("#status")
                return page

            # 1. Chrome MV3 AutoResize bootstrap viewports (25x25 and 100x100) must stay at 360px.
            for bw, bh in ((25, 25), (100, 100)):
                page = open_ext_popup(bw, bh)
                try:
                    for stage in ("early", "settled"):
                        if stage == "settled":
                            page.wait_for_timeout(240)
                        m = measure_popup_geometry(page)
                        assert m["protocol"] == "chrome-extension:", m
                        assert m["htmlComputedW"] == f"{POPUP_WIDTH}px", (bw, bh, stage, m)
                        assert m["bodyComputedW"] == f"{POPUP_WIDTH}px", (bw, bh, stage, m)
                        assert m["htmlRectW"] == POPUP_WIDTH, (bw, bh, stage, m)
                        assert m["bodyRectW"] == POPUP_WIDTH, (bw, bh, stage, m)
                        assert m["scrollWidth"] == POPUP_WIDTH, (bw, bh, stage, m)
                        assert m["inlineWidth"] == "", (bw, bh, stage, m)
                    print(f"PASS mv3-autoresize {bw}x{bh} htmlComputedW=360px (early + settled)")
                finally:
                    page.close()

            # 2. Genuine narrow viewport (320x590): stays 360px during bootstrap, clamps to 320px after settle,
            #    and restores cleanly to 360px when resized back.
            page = open_ext_popup(320, 590)
            try:
                early = measure_popup_geometry(page)
                assert early["htmlComputedW"] == f"{POPUP_WIDTH}px" and early["inlineWidth"] == "", early
                page.wait_for_timeout(240)
                narrow = measure_popup_geometry(page)
                assert narrow["htmlComputedW"] == "320px", narrow
                assert narrow["bodyComputedW"] == "320px", narrow
                assert narrow["inlineWidth"] == "320px", narrow
                assert narrow["scrollWidth"] <= 320 and narrow["bodyScrollWidth"] <= narrow["bodyClientWidth"], narrow
                page.set_viewport_size({"width": POPUP_WIDTH, "height": 590})
                page.wait_for_timeout(50)
                restored = measure_popup_geometry(page)
                assert restored["htmlComputedW"] == f"{POPUP_WIDTH}px", restored
                assert restored["inlineWidth"] == "", restored
                assert restored["scrollWidth"] <= POPUP_WIDTH, restored
                print("PASS mv3-autoresize narrow 320x590 -> 360x590 clamp & restore")
            finally:
                page.close()

            # 3. Genuine sub-320 narrow viewport (240x590): clamps cleanly after settle.
            page = open_ext_popup(240, 590)
            try:
                page.wait_for_timeout(240)
                tight = measure_popup_geometry(page)
                assert tight["htmlComputedW"] == "240px", tight
                assert tight["bodyComputedW"] == "240px", tight
                assert tight["inlineWidth"] == "240px", tight
                print("PASS mv3-autoresize narrow 240x590 clamp")
            finally:
                page.close()

            # 4. Standard desktop viewport (360x590): stays unclamped at 360px.
            page = open_ext_popup(POPUP_WIDTH, 590)
            try:
                page.wait_for_timeout(240)
                std = measure_popup_geometry(page)
                assert std["htmlComputedW"] == f"{POPUP_WIDTH}px", std
                assert std["bodyComputedW"] == f"{POPUP_WIDTH}px", std
                assert std["inlineWidth"] == "", std
                assert std["scrollWidth"] <= POPUP_WIDTH, std
                print("PASS mv3-autoresize standard 360x590 htmlComputedW=360px")
            finally:
                page.close()

            assert not errors, f"Uncaught MV3 popup errors: {errors}"
        finally:
            ctx.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--browser", help="Path to a local Chromium executable")
    parser.add_argument("--source", type=Path, default=ROOT / "browser/chrome")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/qa")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with sync_playwright() as pw:
        serve_chromium = find_chromium(pw, args.browser, allow_branded=True)
        mv3_chromium = find_chromium(pw, args.browser, allow_branded=False)
        browser = pw.chromium.launch(executable_path=serve_chromium, args=["--disable-lcd-text"])
        try:
            print("Chromium", browser.version, serve_chromium)
            for scheme in ("dark", "light"):
                for width in (320, 360):
                    exercise(browser, args.source, args.output, scheme, width)
        finally:
            browser.close()
        exercise_mv3_autoresize(pw, mv3_chromium, args.source)


if __name__ == "__main__":
    main()
