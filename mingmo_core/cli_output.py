"""Write machine-readable UTF-8 on every platform, preserving interactive consoles."""
import json
import sys


def write_json(value, *, indent=None):
    stream = sys.stdout
    pipe = getattr(stream, "buffer", None)
    if pipe is not None and not stream.isatty():
        text = json.dumps(value, ensure_ascii=False, sort_keys=True, indent=indent, allow_nan=False)
        pipe.write((text + "\n").encode("utf-8"))
        return
    encoding = (getattr(stream, "encoding", None) or "utf-8").lower()
    print(json.dumps(value, ensure_ascii=encoding not in ("utf-8", "utf8"), sort_keys=True,
                     indent=indent, allow_nan=False), file=stream)
