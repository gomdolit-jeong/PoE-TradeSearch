"""stat-texts.json 만들기: 거래소 옵션 목록의 글자와 다르게 쓰이는 아이템 옵션 글자를 모은다.

쓰는 법: python tools/build-stat-texts.py
시즌이 바뀌어 새 옵션이 생기면 다시 돌리고, 바뀐 파일로 새 버전을 낸다.

출처(둘 다 MIT 라이선스, Copyright (c) 2020 Alexander Drozdov):
  PoE1  https://github.com/SnosMe/awakened-poe-trade
  PoE2  https://github.com/Kvan7/Exiled-Exchange-2
"""
import json
import re
import sys
import urllib.request
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "src/PoETradeSearch.Core/Data/stat-texts.json"
AGENT = {"User-Agent": "PoETradeSearch/0.7"}
RAW = "https://raw.githubusercontent.com/{}/master/renderer/public/data/{}/stats.ndjson"
APT, EE2 = "SnosMe/awakened-poe-trade", "Kvan7/Exiled-Exchange-2"
SOURCES = [
    (APT, "ko", "https://poe.kakaogames.com/api/trade/data/stats"),
    (APT, "en", "https://www.pathofexile.com/api/trade/data/stats"),
    (EE2, "ko", "https://poe.kakaogames.com/api/trade2/data/stats"),
    (EE2, "en", "https://www.pathofexile.com/api/trade2/data/stats"),
]
# 아이템에서 읽는 옵션 묶음만. pseudo, 용병, 스킬은 다른 방법으로 맞춘다.
GROUPS = {"explicit", "implicit", "fractured", "crafted", "enchant", "scourge", "crucible", "rune", "desecrated", "sanctum"}
# StatMatcher.OppositeWords와 같은 짝: 이 차이는 프로그램이 알아서 맞춘다.
OPPOSITES = [("increased", "reduced"), ("more", "less"), ("증가", "감소"), ("증폭", "감폭"), ("가속", "감속")]
NUMBER = re.compile(r"[+-]?(?:#|\d+(?:\.\d+)?)")
LOCAL = re.compile(r"( \(Local\)|\(특정\))$")


def fetch(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers=AGENT), timeout=60) as r:
        return r.read().decode("utf-8")


def lines(text):
    return "\n".join(l.strip() for l in text.split("\n"))


def key(text):
    """부호만 다른 글자를 같게 본다. 글자 안 숫자는 그대로 둔다."""
    return re.sub(r"[+-](?=[#\d])", "", LOCAL.sub("", lines(text)))


def swaps(text):
    yield text
    for a, b in OPPOSITES:
        for x, y in ((a, b), (b, a)):
            yield re.sub(rf"\b{x}\b", y, text)


def collect(repo, lang, stats_url):
    trade = {}
    for group in json.loads(fetch(stats_url))["result"]:
        for e in group["entries"]:
            trade[e["id"]] = e["text"]
    for line in fetch(RAW.format(repo, lang)).splitlines():
        if not line.strip():
            continue
        entry = json.loads(line)
        for stat in entry.get("stats") or [entry]:
            ids = (stat.get("trade") or {}).get("ids") or {}
            inverted = bool((stat.get("trade") or {}).get("inverted"))
            known = [i for g in ids.values() for i in g or [] if i in trade and i.split(".")[0] in GROUPS
                     # 무궁한 주얼은 지도자 이름으로 따로 맞춘다.
                     and "pseudo_timeless" not in i]
            for number in dict.fromkeys(i.split(".", 1)[1] for i in known):
                texts = [trade[i] for i in known if i.split(".", 1)[1] == number]
                same = {key(s) for t in texts for s in swaps(t)}
                slots = max(t.count("#") for t in texts)
                for m in stat.get("matchers") or []:
                    for text in dict.fromkeys([m["string"], m.get("advanced") or m["string"]]):
                        if key(text) in same or not text.strip():
                            continue
                        alias = {"t": lines(text), "s": number}
                        if "#" not in text and slots > 0 and m.get("value") is not None:
                            alias["v"] = m["value"]
                        if "#" in text and bool(m.get("negate")) != inverted:
                            alias["n"] = True
                        # 수치 자리 수가 달라 어느 수치인지 모르면 "있음"으로만 찾는다.
                        if "#" in text and slots > 1 and text.count("#") != slots:
                            alias["p"] = True
                            alias.pop("n", None)
                        yield alias


def main():
    seen = {}
    for source in SOURCES:
        before = len(seen)
        for alias in collect(*source):
            seen.setdefault((alias["t"], alias["s"]), alias)
        print(*source[:2], len(seen) - before, file=sys.stderr)
    rows = ",\n".join("  " + json.dumps(a, ensure_ascii=False) for a in sorted(seen.values(), key=lambda a: (a["s"], a["t"])))
    notice = ("tools/build-stat-texts.py가 만든 파일. t 아이템 글자, s stat 번호, v 글자에 없는 수치, n 부호 반대, p 있음으로만 검색. "
              "Data from awakened-poe-trade and Exiled-Exchange-2 (MIT License, Copyright (c) 2020 Alexander Drozdov)")
    OUT.write_text('{\n"_": ' + json.dumps(notice, ensure_ascii=False) + ',\n"texts": [\n' + rows + "\n]\n}\n",
                   encoding="utf-8", newline="\n")
    print(len(seen), OUT.stat().st_size, file=sys.stderr)


main()
