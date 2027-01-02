import argparse
import ctypes
import json
import os
from pathlib import Path
import socket
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid


parser = argparse.ArgumentParser()
parser.add_argument("--sample", type=Path, required=True)
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
sample = args.sample.resolve(strict=True)
output = args.output.resolve()
output.mkdir(parents=True, exist_ok=True)
lease = "gtk-collectionview-" + uuid.uuid4().hex
base = "http://127.0.0.1:9223/api/v1/"


class DevFlowHttpError(RuntimeError):
    """An HTTP error response from the DevFlow agent.

    Exposes the parsed ``reason`` field so callers can distinguish genuine
    failures from the protocol's documented transient conditions
    ("stale-capture-epoch", "ui-mutation-busy"), which the real AgentClient
    (see Microsoft.Maui.DevFlow.Client/AgentClient.cs) marks Retryable=true
    and expects callers to re-capture and retry rather than treat as fatal.
    """

    def __init__(self, status, payload):
        super().__init__(payload)
        self.status = status
        try:
            self.body = json.loads(payload)
        except json.JSONDecodeError:
            self.body = None

    @property
    def reason(self):
        return self.body.get("reason") if isinstance(self.body, dict) else None

    @property
    def retryable(self):
        """Whether re-sending the identical request can succeed. A stale capture epoch is
        excluded: the request itself carries the stale epoch, so only re-querying helps."""
        if not isinstance(self.body, dict) or self.reason == "stale-capture-epoch":
            return False
        details = self.body.get("details")
        return (self.reason in REQUEST_RETRYABLE_REASONS
                or self.body.get("retryable") is True
                or (isinstance(details, dict) and details.get("retryable") is True))


ACTION_RETRYABLE_REASONS = {"stale-capture-epoch", "ui-mutation-busy"}
# Read endpoints (ui/elements, ui/tree, hit-test, ...) report a disjoint pair of transient
# reasons for the same underlying race — see AgentClient.GetStringWithRetryableUiReadAsync in
# Microsoft.Maui.DevFlow.Client/AgentClient.cs, which retries exactly these for up to 2s before
# surfacing an error to the caller.
READ_RETRYABLE_REASONS = {"capture-changed-during-read", "native-probe-busy"}
# Transient responses every request() retries in place: the UI changed while it was read or
# captured (ui/screenshot returns 409 capture-changed-during-read too), or a native probe or
# another mutation held the UI thread. Responses with details.retryable=true are retried as well.
# A mutation's ui-mutation-busy isn't retried in place: the agent already spent its admission wait,
# so the outer with_capture_retry handles it.
REQUEST_RETRYABLE_REASONS = READ_RETRYABLE_REASONS | {"ui-mutation-busy"}
REQUEST_RETRY_FIRST_DELAY = 0.1
REQUEST_RETRY_MAX_DELAY = 1.0


def send(route, body, method, raw, timeout):
    req = urllib.request.Request(
        base + route,
        data=json.dumps(body).encode() if body is not None else None,
        method=method,
        headers={"Content-Type": "application/json", "X-DevFlow-Lease": lease},
    )
    try:
        with urllib.request.urlopen(req, timeout=timeout) as response:
            data = response.read()
            return data if raw else json.loads(data)
    except urllib.error.HTTPError as error:
        raise DevFlowHttpError(error.code, error.read().decode()) from error


def request(route, body=None, method=None, raw=False):
    # All attempts share one budget, so callers' own deadlines (with_retry, the final screenshot
    # loop) still bound the total wait. A mutation gets headroom over the agent's 10 s mutation
    # admission wait (AgentHttpServer.MutationAdmissionTimeout), so its retryable busy response
    # arrives before the client times out.
    read = body is None and method in (None, "GET")
    deadline = time.monotonic() + (10 if read else 15)
    last_error = None
    attempt = 0
    while True:
        attempt += 1
        try:
            return send(route, body, method, raw, max(deadline - time.monotonic(), 0.5))
        except DevFlowHttpError as error:
            # Shorten the last backoff so one more attempt still gets at least 0.5 s.
            remaining = deadline - time.monotonic()
            delay = min(REQUEST_RETRY_FIRST_DELAY * 2 ** (attempt - 1), REQUEST_RETRY_MAX_DELAY, remaining - 0.5)
            if (not error.retryable or (not read and error.reason == "ui-mutation-busy") or delay < 0):
                raise
            last_error = error
            print(f"RETRY {route} after HTTP {error.status} {error.reason} (attempt {attempt})", flush=True)
            time.sleep(delay)
        except (socket.timeout, urllib.error.URLError) as error:
            # A retry cut short by the shared budget: surface the transient error a read retried,
            # so outer read loops keep their own retry window. A mutation that timed out may
            # already have run, so it keeps the timeout.
            if read and last_error is not None and isinstance(getattr(error, "reason", error), socket.timeout):
                raise last_error from error
            raise


def with_retry(perform, retryable_reasons, description):
    """Run ``perform()``, retrying on the protocol's documented transient
    responses named in ``retryable_reasons``.

    A background layout/measure pass (frame-clock driven — the same class of
    race already fixed in the native xUnit tests) can legitimately invalidate
    a capture between a query/read and a dependent request that consumes it.
    The real AgentClient marks exactly these reasons Retryable=true (see
    Microsoft.Maui.DevFlow.Client/AgentClient.cs) and documents that callers
    should re-capture/re-read and retry rather than fail outright.
    """
    deadline = time.monotonic() + 20
    while True:
        try:
            return perform()
        except DevFlowHttpError as error:
            if error.reason not in retryable_reasons or time.monotonic() >= deadline:
                raise
            time.sleep(0.1)


def with_capture_retry(perform, description):
    """Run ``perform()`` (which re-queries a fresh captureEpoch and acts on
    it), retrying on the action endpoints' documented transient reasons."""
    return with_retry(perform, ACTION_RETRYABLE_REASONS, description)


def query(**filters):
    def read():
        return request("ui/elements?" + urllib.parse.urlencode(filters, quote_via=urllib.parse.quote))
    return with_retry(read, READ_RETRYABLE_REASONS, "query " + repr(filters))


def save(name, value):
    (output / name).write_text(json.dumps(value, indent=2), encoding="utf-8")


def wait_for(action, description):
    deadline = time.monotonic() + 20
    while True:
        result = action()
        if result:
            return result
        if time.monotonic() >= deadline:
            raise AssertionError("Timed out waiting for " + description)
        time.sleep(0.1)


with (output / "app.log").open("w", encoding="utf-8") as log:
    app = subprocess.Popen(
        ["dotnet", str(sample)],
        cwd=sample.parent,
        env={**os.environ, "GSK_RENDERER": "cairo", "MAUI_SAMPLE_COLLECTIONVIEW": "1"},
        stdout=log,
        stderr=subprocess.STDOUT,
    )
    try:
        deadline = time.monotonic() + 45
        while True:
            if app.poll() is not None:
                raise RuntimeError("GTK sample exited; inspect app.log")
            try:
                status = request("agent/status")
                break
            except urllib.error.URLError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(0.2)
        assert status["app"]["processId"] == app.pid, "Refusing to mutate another process"
        assert status["app"]["name"] == "Linux.Gtk4.Sample", status
        save("identity.json", status)
        granted = request("agent/lease", {
            "action": "claim", "leaseId": lease, "holderKind": "test",
            "label": "GTK CollectionView CI",
        })
        assert granted["allowed"], granted

        def set_selected_index():
            picker = wait_for(lambda: query(type="Picker"), "example picker")[0]
            return request("ui/elements/" + picker["id"] + "/properties/SelectedIndex",
                           {"value": "3", "captureEpoch": picker["captureEpoch"]}, "PUT")

        selected = with_capture_retry(set_selected_index, "set SelectedIndex")
        assert selected["property"] == "SelectedIndex" and selected["value"] == "3", selected

        def set_collection_background():
            collection = wait_for(lambda: query(type="CollectionView"), "CollectionView")[0]
            return request("ui/elements/" + collection["id"] + "/properties/BackgroundColor",
                           {"value": "#FF00FF", "captureEpoch": collection["captureEpoch"]}, "PUT")

        with_capture_retry(set_collection_background, "set collection background")

        # Decode the agent's real element snapshot using GTK itself (no Pillow dependency).
        gtk = ctypes.CDLL("libgtk-4.so.1")
        gtk.gdk_texture_new_from_filename.argtypes = [ctypes.c_char_p, ctypes.c_void_p]
        gtk.gdk_texture_new_from_filename.restype = ctypes.c_void_p
        gtk.gdk_texture_get_width.argtypes = [ctypes.c_void_p]
        gtk.gdk_texture_get_height.argtypes = [ctypes.c_void_p]
        gtk.gdk_texture_download.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t]
        gobject = ctypes.CDLL("libgobject-2.0.so.0")
        gobject.g_object_unref.argtypes = [ctypes.c_void_p]

        def background_is_visible():
            collection = query(type="CollectionView")[0]
            path = output / "collection-background.png"
            path.write_bytes(request("ui/screenshot?elementId=" +
                                     urllib.parse.quote(collection["id"], safe=""), raw=True))
            texture = gtk.gdk_texture_new_from_filename(os.fsencode(path), None)
            assert texture, "GTK could not decode the CollectionView screenshot"
            try:
                width = gtk.gdk_texture_get_width(texture)
                height = gtk.gdk_texture_get_height(texture)
                pixels = (ctypes.c_ubyte * (width * height * 4))()
                gtk.gdk_texture_download(texture, pixels, width * 4)
                offset = (15 * width + width - 20) * 4
                return list(pixels[offset:offset + 4]) == [255, 0, 255, 255]
            finally:
                gobject.g_object_unref(texture)

        wait_for(background_is_visible, "CollectionView background through the native list")

        for name, filters in [
            ("Alice Johnson", {"text": "Alice Johnson"}),
            ("Bob Smith", {"automationId": "Bob Smith"}),
        ]:
            def tap_named_card(name=name, filters=filters):
                cards = wait_for(lambda: query(**filters), name + " realization")
                card = next(card for card in cards if card["text"] == name)
                tapped = request("ui/actions/tap",
                                 {"elementId": card["id"], "captureEpoch": card["captureEpoch"]})
                return card, cards, tapped

            card, cards, tapped = with_capture_retry(tap_named_card, name + " tap")
            save(name + "-query.json", cards)
            assert tapped["success"], tapped
            result = wait_for(lambda: query(text="Tapped: " + name), name + " command outcome")
            assert any(item["text"] == "Tapped: " + name for item in result), result
            save(name + "-tap.json", result)

            # Directly exercise the exact route #619 fixed: GET ui/elements/{id}/properties/{name}
            # with the element id (which legitimately contains a space, e.g. "Alice Johnson")
            # percent-encoded in the URL path. Reads the dot-path "BindingContext.Name", which is
            # literally the property lookup that failed before #619 ("BindingContext.Name not
            # found") because the un-decoded, still-percent-encoded id couldn't match any element.
            encoded_id = urllib.parse.quote(card["id"], safe="")
            property_read = with_retry(
                lambda: request("ui/elements/" + encoded_id + "/properties/BindingContext.Name"),
                READ_RETRYABLE_REASONS,
                name + " BindingContext.Name property read")
            assert property_read["value"] == name, property_read
            save(name + "-property-read.json", property_read)

        def set_horizontal_layout():
            collection = wait_for(lambda: query(type="CollectionView"), "CollectionView")[0]
            return request("ui/elements/" + collection["id"] + "/properties/ItemsLayout",
                           {"value": "HorizontalList", "captureEpoch": collection["captureEpoch"]}, "PUT")

        with_capture_retry(set_horizontal_layout, "set horizontal layout")

        def horizontal_cards():
            alice = query(automationId="Alice Johnson")
            bob = query(automationId="Bob Smith")
            if not alice or not bob:
                return None
            first, second = alice[0]["windowBounds"], bob[0]["windowBounds"]
            return [alice[0], bob[0]] if (first["width"] > 0 and
                second["x"] >= first["x"] + first["width"] and abs(first["y"] - second["y"]) <= 1) else None

        save("horizontal-cards.json", wait_for(horizontal_cards, "non-overlapping horizontal contact cards"))

        for horizontal in (False, True):
            layout = "HorizontalGrid, 2" if horizontal else "VerticalGrid, 2"

            def set_grid_layout():
                collection = wait_for(lambda: query(type="CollectionView"), "CollectionView")[0]
                return request("ui/elements/" + collection["id"] + "/properties/ItemsLayout",
                               {"value": layout, "captureEpoch": collection["captureEpoch"]}, "PUT")

            with_capture_retry(set_grid_layout, "set " + layout)

            def grid_cards():
                # The header occupies position 0; Bob and Carol are positions 2 and 3.
                bob, carol = query(automationId="Bob Smith"), query(automationId="Carol White")
                if not bob or not carol:
                    return None
                first, second = bob[0]["windowBounds"], carol[0]["windowBounds"]
                aligned = abs(first["x"] - second["x"]) <= 1 if horizontal else abs(first["y"] - second["y"]) <= 1
                separated = (second["y"] >= first["y"] + first["height"] if horizontal else
                             second["x"] >= first["x"] + first["width"])
                return [bob[0], carol[0]] if aligned and separated and first["width"] > 0 else None

            save(("horizontal" if horizontal else "vertical") + "-grid-cards.json",
                 wait_for(grid_cards, layout + " contact allocations"))

        save("tree.json", with_retry(
            lambda: request("ui/tree?depth=20"), READ_RETRYABLE_REASONS, "final tree capture"))
        deadline = time.monotonic() + 10
        while True:
            try:
                (output / "screenshot.png").write_bytes(request("ui/screenshot", raw=True))
                break
            except RuntimeError as error:
                if "Failed to capture screenshot" not in str(error) or time.monotonic() >= deadline:
                    raise
                time.sleep(0.1)
        print("PASS: owned GTK sample; Alice text and Bob AutomationId taps changed status; "
              "BindingContext.Name property reads succeeded for both space-containing element ids.")
    finally:
        if app.poll() is None:
            app.terminate()
            try:
                app.wait(timeout=10)
            except subprocess.TimeoutExpired:
                app.kill()
                app.wait(timeout=5)
