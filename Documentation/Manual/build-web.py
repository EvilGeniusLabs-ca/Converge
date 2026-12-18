"""Make the website articles for evilgeniuslabs.ca/books/converge-help from the
manual's chapter files, so the manual has one source.

For each chapter in web-map.json: take markdown/<file>, drop its "# Title" line
(the site shows the title from the frontmatter), call it a page rather than a
chapter in its opening line, add the frontmatter `egl publish`
needs, point images at ../markdown/assets/ (egl uploads images by path, relative to
the article file), and put each picture's caption under it in italics (the PDF
shows the alt text as the caption; the website does not). Writes web/<file>.

Run from anywhere: python build-web.py
Publishing is separate and done by hand: egl publish web/<file>, in map order.
"""

import json
import re
from pathlib import Path

HERE = Path(__file__).resolve().parent
SOURCE = HERE / "markdown"
OUT = HERE / "web"

IMAGE = re.compile(r"^!\[(?P<caption>[^\]]*)\]\(assets/(?P<path>[^)]+)\)\s*$")


def quote(text: str) -> str:
    return '"' + text.replace("\\", "\\\\").replace('"', '\\"') + '"'


def convert(body: str) -> tuple[str, str]:
    lines = body.split("\n")
    if not lines[0].startswith("# "):
        raise SystemExit("chapter does not start with a '# Title' line")
    title = lines[0][2:].strip()
    out = []
    for line in lines[1:]:
        match = IMAGE.match(line)
        if match:
            out.append(f"![{match['caption']}](../markdown/assets/{match['path']})")
            out.append("")
            out.append(f"*{match['caption']}*")
        else:
            out.append(line)
    text = "\n".join(out).strip("\n") + "\n"
    # Each chapter is one page on the website
    text = text.replace("This chapter helps you", "This page helps you", 1)
    return title, text


def main() -> None:
    config = json.loads((HERE / "web-map.json").read_text(encoding="utf-8"))
    OUT.mkdir(exist_ok=True)
    for old in OUT.glob("*.md"):
        old.unlink()
    for article in config["articles"]:
        title, body = convert((SOURCE / article["file"]).read_text(encoding="utf-8"))
        front = "\n".join([
            "---",
            "type: article",
            f"title: {quote(title)}",
            f"slug: {quote(article['slug'])}",
            f"book_slug: {quote(config['book_slug'])}",
            f"chapter_slug: {quote(article['chapter_slug'])}",
            f"position: {article['position']}",
            "draft: false",
            "---",
        ])
        (OUT / article["file"]).write_text(front + "\n\n" + body, encoding="utf-8", newline="\n")
        print(f"web/{article['file']}: {article['chapter_slug']}/{article['slug']}")


if __name__ == "__main__":
    main()
