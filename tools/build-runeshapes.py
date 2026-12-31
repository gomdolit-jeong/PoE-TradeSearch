#!/usr/bin/env python3
"""
PoE2DB의 '룬형태 조합'(Runeshape Combinations) 한글 페이지에서
전체 룬 목록(33개)과 조합식(324개)을 추출해
src/PoETradeSearch.Core/Data/runeshapes.json 을 생성합니다.

실행:
  python tools/build-runeshapes.py
"""
import html as html_lib
import json
import os
import re
import urllib.request
from collections import Counter

URL = "https://poe2db.tw/kr/Runeshape_Combinations"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_JSON = os.path.join(ROOT, "src", "PoETradeSearch.Core", "Data", "runeshapes.json")


def fetch_html(url: str) -> str:
    req = urllib.request.Request(url, headers={"User-Agent": "PoETradeSearch/build-runeshapes"})
    return urllib.request.urlopen(req, timeout=30).read().decode("utf-8", "ignore")


def classify(reward: str, css_class: str) -> str:
    c = css_class.lower()
    if "고유" in reward or "unique" in c:
        return "고유"
    if "합금" in reward:
        return "합금"
    if "젬" in reward or "gem" in c:
        return "젬"
    if "soulcore" in c or "룬" in reward or "영혼 핵" in reward or "우상" in reward or "부적" in reward or "유산" in reward:
        return "룬·핵"
    if "currency" in c or any(k in reward for k in [
        "오브", "화폐", "거울", "머리카락", "파편", "두루마리", "조각", "에센스", "징조", "촉매", "결정", "은혜", "열쇠"
    ]):
        return "화폐"
    return "기타"


def main() -> None:
    page = fetch_html(URL)
    idx = page.find('id="룬형태조합"')
    if idx < 0:
        raise RuntimeError("룬형태조합 탭을 찾지 못했습니다.")
    sub = page[idx:]

    # 1. 상단 아이콘 목록에서 모든 룬 추출
    first_rune = sub.find("RemnantRuneFire")
    end_icons = sub.find("</div>", first_rune)
    icon_block = sub[first_rune - 150 : end_icons]
    runes = []
    seen = set()
    for m in re.finditer(
        r'src="(https://cdn\.poe2db\.tw/image/[^"]+/(Remnant(?:Rare)?Rune\w+)\.webp)"[^>]*data-bs-title="([^"]+)"',
        icon_block,
    ):
        url, rid, title = m.group(1), m.group(2), html_lib.unescape(m.group(3)).strip()
        name = re.sub(r"^Level\s+\d+\s*-\s*\d+\s*", "", title).strip()
        if rid not in seen:
            seen.add(rid)
            runes.append({
                "id": rid,
                "name": name,
                "rare": "RareRune" in rid,
                "iconUrl": url,
            })

    # 2. 조합 카드 목록 추출
    grid_start = sub.find('class="row row-cols-1')
    next_tab = sub.find('<div id="', grid_start)
    grid_sub = sub[grid_start:next_tab] if next_tab > 0 else sub[grid_start:]
    cols = grid_sub.split('<div class="col">')[1:]

    recipes = []
    for col in cols:
        top_end = col.find("</div></div><div>")
        top = col[:top_end] if top_end > 0 else col[:600]
        body = col[top_end:] if top_end > 0 else col

        # 첫 번째 <div> 안에서 <span class="default small"> 앞까지의 텍스트 전체를 보상으로 읽는다.
        # ("<span>아주 희귀한 <span class='KeywordPopups'>고유</span> 아이템</span>"처럼 중첩 span이 있음)
        first_div = re.search(r'<div class="d-flex justify-content-between">\s*<div>(.*?)</div>', top, re.S)
        reward_html = first_div.group(1) if first_div else top
        lm = re.search(r'<span class="default small">([^<]+)</span>', reward_html)
        level = lm.group(1).strip() if lm else ""
        if lm:
            reward_html = reward_html[: lm.start()]
        reward = re.sub(r"<[^>]+>", "", reward_html).strip()
        reward = html_lib.unescape(re.sub(r"\s+", " ", reward)).strip()

        cm = re.search(r'<a[^>]*class="([^"]+)"', top)
        css_class = cm.group(1) if cm else ""

        # 수량 표시 분리("완벽한 카오스 오브 x3" -> lookupName="완벽한 카오스 오브", qty=3)
        qm = re.match(r"^(.+?)\s*x(\d+)$", reward)
        if qm:
            lookup_name = qm.group(1).strip()
            qty = int(qm.group(2))
        else:
            lookup_name = reward
            qty = 1

        rids = re.findall(r"/(Remnant(?:Rare)?Rune\w+)\.webp", body)
        if not reward or not rids:
            continue

        entry = {
            "reward": reward,
            "category": classify(reward, css_class),
            "runes": rids,
        }
        if level:
            entry["level"] = level
        if qty > 1:
            entry["itemName"] = lookup_name
            entry["quantity"] = qty
        recipes.append(entry)

    # 출력 JSON에는 iconUrl 대신 id만 남긴다(아이콘은 Assets/Runes/{id}.png 내장).
    out_data = {
        "source": URL,
        "runes": [{"id": r["id"], "name": r["name"], "rare": r["rare"]} for r in runes],
        "recipes": recipes,
    }
    os.makedirs(os.path.dirname(OUT_JSON), exist_ok=True)
    with open(OUT_JSON, "w", encoding="utf-8") as f:
        json.dump(out_data, f, ensure_ascii=False, indent=2)

    print(f"Wrote {OUT_JSON}: {len(runes)} runes, {len(recipes)} recipes")
    print("Categories:", Counter(r["category"] for r in recipes))
    # 아이콘 URL 목록은 임시 파일로도 남겨 PowerShell 변환 스크립트가 쓸 수 있게 함
    urls_path = os.path.join(ROOT, "tools", ".rune-urls.tmp.json")
    with open(urls_path, "w", encoding="utf-8") as f:
        json.dump({r["id"]: r["iconUrl"] for r in runes}, f, indent=2)


if __name__ == "__main__":
    main()
