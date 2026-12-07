"""Transport-neutral control of one player's workshop session."""
from uuid import uuid4
from .session import GameSession


class Conflict(ValueError):
    pass


class Workshop:
    def __init__(self):
        self.saved = None
        self._start(GameSession.new("A", "independent"))

    def _start(self, session):
        self.session = session
        self.session_id = uuid4().hex
        self.revision = 0

    def state(self):
        return {"session_id": self.session_id, "revision": self.revision,
                "has_save": self.saved is not None, "view": self.session.view()}

    def request(self, route, payload=None):
        if route == "/api/state" and payload is None:
            return self.state()
        if not isinstance(payload, dict):
            raise ValueError("请求格式有误。")
        if route == "/api/new":
            self._start(GameSession.new(payload["variant"], payload["buyer_use"]))
            return self.state()
        if (payload.get("session_id") != self.session_id or type(payload.get("revision")) is not int
                or payload["revision"] != self.revision):
            raise Conflict("这一步已经处理。请刷新当前进度。")
        if route == "/api/act":
            self.session.act(payload["action"])
        elif route == "/api/save":
            self.saved = self.session.dump()
        elif route == "/api/load":
            if self.saved is None:
                raise ValueError("还没有存档。")
            self._start(GameSession.load(self.saved))
            return self.state()
        else:
            raise ValueError("未知操作。")
        self.revision += 1
        return self.state()
