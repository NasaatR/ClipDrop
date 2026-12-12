"""Optional Chromium rendering probe. Developer dependencies: playwright and Pillow.

Serve the packaged popup entirely through a Playwright route. This exercises the
real HTML, CSS and JS with a disposable in-memory profile, never a user's files.
"""
import argparse
from io import BytesIO
from math import floor, ceil
from pathlib import Path
from urllib.parse import urlparse

from PIL import Image
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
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
        page.fill("#recentFilter", "missing")
        assert page.locator(".recent-item").count() == 0 and page.is_visible("#recentEmpty")
        page.locator(".switch-row").click()
        page.wait_for_function("document.querySelector('#status').textContent.includes('cleared')")
        assert page.input_value("#recentFilter") == "" and not page.is_visible("#recentFilter")
        assert page.locator(".recent-item").count() == 0
        capture("paused")
        page.emulate_media(forced_colors="active")
        assert page.evaluate("getComputedStyle(document.querySelector('.switch-track')).borderStyle === 'solid'")
    finally:
        page.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--browser", help="Path to a local Chromium executable")
    parser.add_argument("--source", type=Path, default=ROOT / "browser/chrome")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/qa")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=args.browser)
        try:
            print("Chromium", browser.version)
            for scheme in ("dark", "light"):
                for width in (320, 360):
                    exercise(browser, args.source, args.output, scheme, width)
        finally:
            browser.close()


if __name__ == "__main__":
    main()
