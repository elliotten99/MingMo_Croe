"""Real-click developer acceptance; Playwright is not an app dependency.

Start the prototype separately, then run:
    python tests/browser_prototype.py --base-url http://127.0.0.1:8000
For the same UI backed by local Pyodide, add --static (DOM checks only).
Screenshots and the observed case report are written beneath --output-dir.
External HTTP hosts are blocked and recorded in both modes.
"""
import argparse
import json
from pathlib import Path
from urllib.parse import urljoin, urlsplit

from playwright.sync_api import expect, sync_playwright


EXPECTED_OUTPUT = {("A", "work"): 2, ("A", "material"): 1, ("A", "none"): 1,
                   ("B", "work"): 1, ("B", "material"): 2, ("B", "none"): 1}
NODES = (1, 3, 4, 6, 7, 8, 9)


class NetworkAudit:
    """Observe browser/API traffic and block every HTTP host except the app's."""
    def __init__(self, base_url):
        self.allowed_host = urlsplit(base_url).hostname
        self.requests = 0
        self.external_hosts = set()
        self.blocked = 0
        self.external_successes = []

    def external(self, url):
        parsed = urlsplit(url)
        return parsed.scheme in ("http", "https") and parsed.hostname != self.allowed_host

    def observe_request(self, url):
        self.requests += 1
        if self.external(url):
            self.external_hosts.add(urlsplit(url).hostname)

    def observe_response(self, url, status):
        if self.external(url) and 200 <= status < 300:
            self.external_successes.append(dict(host=urlsplit(url).hostname, status=status))

    def route(self, route):
        if self.external(route.request.url):
            self.external_hosts.add(urlsplit(route.request.url).hostname)
            self.blocked += 1
            route.abort("blockedbyclient")
        else:
            route.continue_()

    def report(self):
        return dict(allowed_host=self.allowed_host, observed_requests=self.requests,
                    external_hosts=sorted(self.external_hosts), blocked_external_requests=self.blocked,
                    successful_external_requests=list(self.external_successes))


class PrototypeBrowserCheck:
    def __init__(self, page, base_url, output_dir, static=False, network=None):
        self.page = page
        self.base_url = base_url.rstrip("/") + "/"
        self.output_dir = output_dir
        self.static = static
        self.last_request = None
        self.last_view = None
        self.screenshots = []
        self.cases = []
        self.new_game_clicks = 0
        self.network = network

    def field(self, test_id, expected):
        value = "" if expected is None else str(expected)
        expect(self.page.get_by_test_id(test_id)).to_have_attribute("data-value", value)

    def envelope(self, value):
        assert set(value) == {"session_id", "revision", "has_save", "view"}, value.keys()
        assert isinstance(value["session_id"], str) and value["session_id"]
        assert type(value["revision"]) is int and value["revision"] >= 0
        assert type(value["has_save"]) is bool
        view = value["view"]
        assert view["actor"] == "maker"
        assert not {"accepted", "arrived", "decision"} & view["order"].keys()
        self.last_view = view
        return view

    def assert_dom(self, day, produced=None, confirmed=0, decision=None, view=None):
        self.field("day", day)
        self.field("produced", produced)
        self.field("confirmed", confirmed)
        self.field("known-decision", decision)
        expect(self.page.get_by_test_id("role")).to_be_visible()
        if view is not None:
            assert view["day"] == day
            assert view["order"]["produced"] == produced
            assert view["order"]["confirmed_received"] == confirmed
            assert view["order"]["known_decision"] == decision
            expected_actions = {action["id"] for action in view["actions"]}
            for action in expected_actions:
                expect(self.page.get_by_test_id("action-" + action)).to_be_visible()
            actual_actions = {
                node.get_attribute("data-testid").removeprefix("action-")
                for node in self.page.locator('[data-testid^="action-"]').all()
                if node.is_visible()
            }
            assert actual_actions == expected_actions, (actual_actions, expected_actions)

    def click(self, test_id, route):
        button = self.page.get_by_test_id(test_id)
        expect(button).to_be_enabled()
        if self.static:
            button.click()
            return None
        with self.page.expect_response(
                lambda response: response.url.rstrip("/").endswith(route)
                and response.request.method == "POST") as pending:
            button.click()
        response = pending.value
        assert response.ok, (route, response.status, response.text())
        self.last_request = response.request.post_data_json
        return self.envelope(response.json())

    def start(self, variant, buyer_use):
        settings = self.page.locator("details.new-game")
        if not settings.evaluate("element => element.open"):
            settings.locator("summary").click()
        expect(settings).to_have_js_property("open", True)
        self.page.get_by_test_id("variant").select_option(variant)
        self.page.get_by_test_id("buyer-use").select_option(buyer_use)
        view = self.click("new-game", "/api/new")
        self.new_game_clicks += 1
        self.assert_dom(0, view=view)
        for action in ("work", "material", "none"):
            expect(self.page.get_by_test_id("action-" + action)).to_be_visible()

    def act(self, action, day, produced=None, confirmed=0, decision=None):
        view = self.click("action-" + action, "/api/act")
        self.assert_dom(day, produced, confirmed, decision, view=view)
        return view

    def duplicate_wait_does_not_advance(self):
        if self.static:
            return
        request = dict(self.last_request)
        assert request["action"] == "wait"
        state_url = urljoin(self.base_url, "api/state")
        before = self.api_request("get", state_url).json()
        self.envelope(before)
        retry = self.api_request("post", urljoin(self.base_url, "api/act"), data=request)
        assert retry.status < 500, retry.status
        if retry.ok:
            self.envelope(retry.json())
        else:
            assert "error" in retry.json()
        after = self.api_request("get", state_url).json()
        assert after == before, "replayed HTTP wait changed the session or clock"

    def api_request(self, method, url, **kwargs):
        if self.network is not None:
            assert not self.network.external(url), "developer API probe must stay on the app host"
            self.network.observe_request(url)
        response = getattr(self.page.request, method)(url, max_redirects=0, **kwargs)
        if self.network is not None:
            self.network.observe_response(response.url, response.status)
        return response

    def save_and_reload_person_in_transit(self):
        view = self.click("save", "/api/save")
        self.assert_dom(1, view=view)
        self.act("wait", 3)
        view = self.click("load", "/api/load")
        self.assert_dom(1, view=view)
        expect(self.page.get_by_test_id("action-wait")).to_be_visible()

    def screenshot(self, name):
        path = self.output_dir / name
        self.page.screenshot(path=str(path), full_page=True)
        self.screenshots.append(path.name)

    def run(self):
        self.page.goto(self.base_url, wait_until="domcontentloaded")
        expect(self.page.get_by_test_id("action-work")).to_be_visible(timeout=180_000)
        for index, ((variant, intervention), output) in enumerate(EXPECTED_OUTPUT.items()):
            for use in ("independent", "set"):
                self.start(variant, use)
                if index == 0 and use == "independent":
                    self.screenshot("00-before-action.png")
                self.act(intervention, 0)
                for day in NODES:
                    self.act("wait", day, output if day >= 4 else None,
                             0 if day < 9 else (output if output == 2 or use == "independent" else 0),
                             None if day < 9 else ("accepted" if output == 2 else
                                                  ("partial" if use == "independent" else "refused")))
                    if index == 0 and use == "independent" and day == 1:
                        self.duplicate_wait_does_not_advance()
                        self.save_and_reload_person_in_transit()
                accepted = output if output == 2 or use == "independent" else 0
                decision = "accepted" if output == 2 else ("partial" if accepted else "refused")
                for action in ("restock", "hold"):
                    expect(self.page.get_by_test_id("action-" + action)).to_be_visible()
                next_action = "restock" if (variant, intervention, use) in {
                    ("A", "work", "independent"), ("B", "none", "set")} else "hold"
                self.act(next_action, 9, output, accepted, decision)
                if next_action == "restock":
                    self.act("wait", 10, output, accepted, decision)
                    self.act("wait", 12, output, accepted, decision)
                    expect(self.page.get_by_test_id("action-wait")).to_have_count(0)
                    self.screenshot(f"after-{variant}-{intervention}-{use}-restock.png")
                else:
                    expect(self.page.get_by_test_id("action-hold")).to_have_count(0)
                    expect(self.page.get_by_test_id("action-wait")).to_have_count(0)
                    if index == 0 and use == "set":
                        self.screenshot("after-A-work-set-hold.png")
                self.cases.append(dict(variant=variant, intervention=intervention, buyer_use=use,
                                       produced=output, confirmed=accepted, decision=decision,
                                       next_action=next_action, final_day=12 if next_action == "restock" else 9))
        return dict(mode="static DOM" if self.static else "HTTP and DOM", cases=self.cases,
                    screenshots=self.screenshots,
                    real_clicks=True, new_game_button_clicks=self.new_game_clicks, in_transit_save_load=True,
                    duplicate_http_wait_checked=not self.static)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-url", default="http://127.0.0.1:8000")
    parser.add_argument("--output-dir", type=Path, default=Path("evidence/prototype-browser"))
    parser.add_argument("--static", action="store_true", help="Check the shared static/Pyodide UI without HTTP assertions")
    parser.add_argument("--headed", action="store_true")
    parser.add_argument("--chromium", help="Optional installed Chromium executable")
    args = parser.parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)
    errors = []
    network = NetworkAudit(args.base_url)
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(headless=not args.headed, executable_path=args.chromium)
        context = browser.new_context(viewport={"width": 1280, "height": 900}, service_workers="block")
        context.on("request", lambda request: network.observe_request(request.url))
        context.on("response", lambda response: network.observe_response(response.url, response.status))
        context.route("**/*", network.route)
        page = context.new_page()
        page.set_default_timeout(30_000)
        page.on("pageerror", lambda error: errors.append(str(error)))
        check = PrototypeBrowserCheck(page, args.base_url, args.output_dir, args.static, network)
        try:
            report = check.run()
            assert not errors, errors
            assert not network.external_successes, network.external_successes
        except Exception as exc:
            page.screenshot(path=str(args.output_dir / "failure.png"), full_page=True)
            failure = dict(status="failed", error=str(exc), cases=check.cases,
                           screenshots=[*check.screenshots, "failure.png"],
                           network=network.report(), page_errors=errors)
            (args.output_dir / "browser-results.json").write_text(
                json.dumps(failure, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
            raise
        finally:
            browser.close()
    report["page_errors"] = errors
    report["network"] = network.report()
    (args.output_dir / "browser-results.json").write_text(
        json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
