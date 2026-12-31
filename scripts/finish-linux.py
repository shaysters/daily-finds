"""Puts what Google gave out for this app into the finished Linux downloads, right before they are published.

python -X utf8 scripts/finish-linux.py FOLDER

GitHub builds the packages without it, so that it is never in the public code. FOLDER holds the .deb and .tar.gz files, which are
changed in place. A file that has it already is left alone. It puts nothing online.
"""
import copy, io, sys, tarfile
from compression import zstd
from pathlib import Path

GOOGLE = Path(__file__).resolve().parent.parent.parent / "DailyFinds-google-key" / "google.json"
NAME = "Google.json"


def with_google(packed, google):
    """The same tar, with the file next to DailyFinds.Core.dll."""
    out, done = io.BytesIO(), False
    with tarfile.open(fileobj=io.BytesIO(packed)) as old, tarfile.open(fileobj=out, mode="w", format=tarfile.GNU_FORMAT) as new:
        members = old.getmembers()
        if any(Path(member.name).name == NAME for member in members): return None
        for member in members:
            new.addfile(member, old.extractfile(member) if member.isreg() else None)
            if Path(member.name).name == "DailyFinds.Core.dll":
                extra = copy.copy(member)
                extra.name, extra.size, extra.mode, extra.pax_headers = str(Path(member.name).parent.as_posix()) + "/" + NAME, len(google), 0o644, {}
                if member.name.startswith("./") and not extra.name.startswith("./"): extra.name = "./" + extra.name
                new.addfile(extra, io.BytesIO(google))
                done = True
    if not done: sys.exit("There is no DailyFinds.Core.dll in it.")
    return out.getvalue()


def deb(data, google):
    """A .deb is a small archive of three files, and the last one holds the app."""
    if not data.startswith(b"!<arch>\n"): sys.exit("This is not a .deb.")
    out, at = bytearray(data[:8]), 8
    while at < len(data):
        head = data[at:at + 60]; size = int(head[48:58]); body = data[at + 60:at + 60 + size]; at += 60 + size + size % 2
        if head[:16].strip().rstrip(b"/") == b"data.tar.zst":
            packed = with_google(zstd.decompress(body), google)
            if packed is None: return None
            body = zstd.compress(packed, level=19)
            head = head[:48] + str(len(body)).ljust(10).encode() + head[58:]
        elif head.startswith(b"data.tar"): sys.exit("This .deb is packed in another way: " + head[:16].decode())
        out += head + body + b"\n" * (len(body) % 2)
    return bytes(out)


def main():
    import gzip
    google, files = GOOGLE.read_bytes(), sorted(path for path in Path(sys.argv[1]).iterdir() if path.name.endswith((".deb", ".tar.gz")))
    if not files: sys.exit("There are no Linux downloads there.")
    for path in files:
        data = path.read_bytes()
        if path.name.endswith(".deb"): made = deb(data, google)
        else:
            packed = with_google(gzip.decompress(data), google)
            made = packed and gzip.compress(packed, 9)
        if made: path.write_bytes(made)
        print(path.name, "finished" if made else "was finished already")


main()
