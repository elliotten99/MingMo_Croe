/* All world commands execute in the packaged Python interpreter. */
(() => {
  const key = "mingmo.issue2.playtest.v1.slot";
  let ready;
  async function boot() {
    const py = await loadPyodide({indexURL: new URL("./runtime/", document.baseURI).href});
    const archive = await fetch(new URL("./workshop.zip", document.baseURI));
    if (!archive.ok) throw Error("工坊文件未能加载，请重新打开预览。");
    py.unpackArchive(await archive.arrayBuffer(), "zip");
    py.runPython(`
import json
from prototype.controller import Workshop
from prototype.session import GameSession
workshop = Workshop()
def request_workshop(route, payload):
    try:
        view = workshop.request(route, json.loads(payload))
        return json.dumps({"ok": view}, ensure_ascii=False)
    except (KeyError, TypeError, ValueError) as exc:
        return json.dumps({"error": str(exc)}, ensure_ascii=False)
`);
    let previous;
    try { previous = localStorage.getItem(key); } catch { /* Private previews can still play. */ }
    if (previous) {
      py.globals.set("stored_slot", previous);
      try { py.runPython("workshop.saved = GameSession.load(json.loads(stored_slot)).dump()"); }
      catch { /* An unreadable legacy slot must not prevent a fresh game. */ }
    }
    return py;
  }
  window.prototypeTransport = async (route, payload) => {
    const py = await (ready ||= boot());
    const call = py.globals.get("request_workshop");
    let reply;
    try { reply = JSON.parse(call(route, JSON.stringify(payload ?? null))); }
    finally { call.destroy(); }
    if (reply.error) throw Error(reply.error);
    if (route === "/api/save") {
      try { localStorage.setItem(key, py.runPython("json.dumps(workshop.saved, ensure_ascii=False)")); }
      catch { /* The Python slot remains available for this open preview. */ }
    }
    return reply.ok;
  };
})();
