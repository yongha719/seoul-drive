"""Reduce the 2026 Q3 SEMAS retail survey to anonymous, floor-specific trades.

The player only receives meshed signs. No store names, business identifiers,
street addresses, phone numbers, unit numbers or coordinates enter the table.
"""
import csv
import json
from collections import Counter, defaultdict
from functools import lru_cache
from io import TextIOWrapper
from zipfile import ZipFile

from shapely import Point, Polygon, STRtree

from corridor import GEOMETRY, local
from region import GEOGRAPHIC, inside
from seoul_data import PROJECTION, ROOT, SOURCE


ARCHIVE = SOURCE / "shops-202609.zip"
TABLE = ROOT / "Docs/TenantMix.csv"
FIELDS = ("way", "floor", "sign", "style", "count")
ALLOWED = {"commercial", "retail", "office", "hotel", "hospital", "yes", "상업"}
# Seven shared material sets. Labels are selected from these literals only.
DETAILED = {
    "카페": ("카페", 0),
    "빵/도넛": ("베이커리", 0),
    "토스트/샌드위치/샐러드": ("샌드위치", 0),
    "부동산 중개/대리업": ("부동산", 1),
    "세무사": ("세무사", 1),
    "변리사": ("특허사무소", 1),
    "변호사": ("법률사무소", 1),
    "법무사": ("법무사", 1),
    "치과의원": ("치과", 1),
    "피부/비뇨기과 의원": ("의원", 1),
    "한의원": ("한의원", 1),
    "동물병원": ("동물병원", 1),
    "광고 대행업": ("광고기획", 1),
    "인테리어 디자인업": ("인테리어", 1),
    "건축 설계 및 관련 서비스업": ("건축사무소", 1),
    "백반/한정식": ("한식", 2),
    "일식 회/초밥": ("초밥", 2),
    "국/탕/찌개류": ("국밥", 2),
    "경양식": ("경양식", 2),
    "김밥/만두/분식": ("분식", 2),
    "피자": ("피자", 2),
    "버거": ("버거", 2),
    "치킨": ("치킨", 2),
    "국수/칼국수": ("국수", 2),
    "돼지고기 구이/찜": ("삼겹살", 2),
    "소고기 구이/찜": ("갈비", 2),
    "족발/보쌈": ("족발", 2),
    "마라탕/훠궈": ("마라탕", 2),
    "베트남식 전문": ("쌀국수", 2),
    "생맥주 전문": ("생맥주", 2),
    "요리 주점": ("주점", 2),
    "노래방": ("노래방", 3),
    "태권도/무술학원": ("체육관", 3),
    "헬스장": ("피트니스", 3),
    "골프 연습장": ("골프연습장", 3),
    "요가/필라테스 학원": ("필라테스", 3),
    "당구장": ("당구장", 3),
    "음악학원": ("음악학원", 3),
    "미술학원": ("미술학원", 3),
    "학원": ("학원", 3),
    "독서실/스터디 카페": ("스터디카페", 3),
    "약국": ("약국", 4),
    "꽃집": ("꽃집", 4),
    "안경렌즈 소매업": ("안경", 4),
    "사진촬영업": ("사진관", 5),
    "미용실": ("헤어", 5),
    "피부 관리실": ("피부관리", 5),
    "네일숍": ("네일", 5),
    "시계/귀금속 소매업": ("주얼리", 5),
    "화장품 소매업": ("화장품", 5),
    "문구/회화용품 소매업": ("문구", 5),
    "핸드폰 소매업": ("휴대폰", 6),
    "편의점": ("편의점", 6),
    "세탁소": ("세탁", 6),
    "슈퍼마켓": ("마트", 6),
    "자동차 정비소": ("자동차 정비", 6),
}
GENERAL = {
    "한식": ("한식", 2),
    "일식": ("일식", 2),
    "중식": ("중화요리", 2),
    "서양식": ("레스토랑", 2),
    "일반 교육": ("학원", 3),
    "의원": ("의원", 1),
    "병원": ("병원", 1),
    "회계·세무": ("회계사무소", 1),
    "여행사·보조": ("여행사", 3),
    "섬유·의복·신발 소매": ("의류", 5),
    "식료품 소매": ("식품", 6),
    "애완동물·용품 소매": ("펫샵", 5),
}


def classify(detail, group):
    return DETAILED.get(detail, GENERAL.get(group.strip()))


def floor_number(value):
    return int(value) if value in {"1", "2", "3", "4", "5"} else None


class LocatedTrades:
    """Require one unambiguous footprint. Do not snap across roads."""

    def __init__(self, buildings):
        shapes = [
            Polygon([(p["x"], p["z"]) for p in b["p"]])
            for b in buildings
        ]
        self.tree = STRtree(shapes)
        self.ways = [b["id"] for b in buildings]

    def locate(self, x, z):
        hits = self.tree.query(Point(x, z), predicate="covered_by")

        return self.ways[hits[0]] if len(hits) == 1 else None


def read_trades(buildings, archive=ARCHIVE, region="서울", bounds=GEOGRAPHIC):
    index = LocatedTrades(buildings)
    counts = Counter()
    matched = set()
    floor_rows = 0

    @lru_cache(maxsize=32768)
    def locate(lon, lat):
        x, z = local(PROJECTION.transform(lon, lat))

        return index.locate(x, z)

    with ZipFile(archive) as data:
        filename, = [p for p in data.namelist() if f"_{region}_" in p and p.endswith(".csv")]

        with data.open(filename) as raw:
            reader = csv.reader(TextIOWrapper(raw, encoding="utf-8-sig", newline=""))
            fields = next(reader)
            x = fields.index("경도")
            y = fields.index("위도")
            storey = fields.index("층정보")
            detail = fields.index("상권업종소분류명")
            group = fields.index("상권업종중분류명")

            for row in reader:
                floor = floor_number(row[storey])

                if floor is None or not row[x] or not row[y]:
                    continue

                lon = float(row[x])
                lat = float(row[y])

                if not inside(bounds, lon, lat):
                    continue

                way = locate(lon, lat)

                if way is None:
                    continue

                floor_rows += 1
                matched.add(way)
                trade = classify(row[detail], row[group])

                if trade is not None:
                    sign, style = trade
                    counts[way, floor, sign, style] += 1

    print("Single-footprint matches", len(matched), "floor rows", floor_rows)

    return counts


def optimize(tally, floors):
    """One face per building, six bays and at most two upper signs."""
    result = []
    above = set()
    ground = 0
    order = sorted(tally, key=lambda k: (k[0], -tally[k], k[1]))

    for floor, sign, style in order:
        if floor > floors:
            continue

        if floor == 1:
            if ground == 6:
                continue

            ground += 1
        else:
            if len(above) == 2 or floor in above:
                continue

            above.add(floor)

        result.append(dict(floor=floor, sign=sign, style=style))

    return result


def attach(buildings, counts=None):
    if counts is None:
        with TABLE.open(encoding="utf-8-sig", newline="") as source:
            counts = {
                (int(row["way"]), int(row["floor"]), row["sign"], int(row["style"])): int(row["count"])
                for row in csv.DictReader(source)
            }

    per_building = defaultdict(Counter)

    for (way, floor, sign, style), number in counts.items():
        per_building[way][floor, sign, style] += number

    for site in buildings:
        site.pop("trades", None)

        if site["use"] not in ALLOWED or site["near"] > 40:
            continue

        selected = optimize(per_building[site["id"]], site["levels"] or 5)

        if selected:
            site["trades"] = selected


def main():
    source = GEOMETRY / "City.json"
    data = json.loads(source.read_bytes())
    buildings = data["buildings"]
    counts = read_trades(buildings)

    with TABLE.open("w", encoding="utf-8-sig", newline="") as target:
        writer = csv.writer(target, lineterminator="\n")

        writer.writerow(FIELDS)

        for key, count in sorted(counts.items()):
            writer.writerow((*key, count))

    attach(buildings, counts)
    items = [site["trades"] for site in buildings if "trades" in site]
    floors = Counter(row["floor"] for rows in items for row in rows)

    source.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print("Supported shops", sum(counts.values()), "eligible outlines", len(items), "slots", floors)


if __name__ == "__main__":
    main()
