"""Build the offline glyph atlas for road markings, plates, shops and bus signs."""
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from corridor import GEOMETRY, OUT

SYSTEM = (
    "서울특별시 강남구 테헤란로 언주로 선릉로 역삼로 강남역 국기원입구 역삼역 고등교육재단 "
    "선릉역 포스코사거리 삼성역 코엑스 잠실대교 도성초교 개나리아파트 르네상스사거리 르네상스호텔 "
    "양재역 강남대로 도곡동 개포동 수서역 매봉역 선릉공원 동호대교 성수대교 선정릉역 한티역 도곡역 "
    "서초역 성남 잠실 종합운동장 공항터미널 청담대교 논현동 논현로 압구정역 삼성동 신사역 은행 "
    "버스 전용 어린이 보호구역 천천히 주의 정류장 환승 지하철 출구 입구 사거리 택시 "
    "카페 약국 병원 의원 서점 편의점 안경 빌딩 식당 한식 국수 부동산 인테리어 "
    "늘봄 서울내과 그린 우리 중앙 해든 책방 커피 소담 서울은행 월드파크 미소치과 "
    "주차 금지 렌터카 산책길 첫차 막차 문의 출발 도착 경기 급행 강남구청 시내버스 "
    "서울의 오늘을 달립니다 안전한 우리 동네 대중교통으로 함께 하차 저상 출입문 내리는 곳 타는 곳 "
    "가나다라마바아사자허호배서하개나리 정비 승차 출입문 우회전 정지 따릉이 서울자전거 대여소 "
    "롯데백화점 강남점 별관 선정릉 삼릉공원 스튜디오 정문 상가 주차장 경비실 관리실 택배 입구 "
    "원두 로스터리 브런치 매일 영업 시간 드라이 클리닝 점심 특선 상가 월세 전세 매매 상담 "
    "센터필드 강남대로 테헤란로 이면도로 논현로 선릉로 언주로 일방통행 빈차 예약 출구 골목길 천천히 "
)
ROOT = OUT.parent
SIZE = 64
COLS = 32


def main():
    city = json.loads((GEOMETRY / "City.json").read_text(encoding="utf-8"))
    road = json.loads((GEOMETRY / "Road.json").read_text(encoding="utf-8"))
    names = "".join(b["name"] for b in city["buildings"] if b["near"] < 50)
    names += "".join(trade["sign"] for b in city["buildings"] for trade in b.get("trades", []))
    transit = json.loads((OUT / "Transit.json").read_text(encoding="utf-8"))

    streets = json.loads((GEOMETRY / "District.json").read_text(encoding="utf-8"))
    names += "".join(way["name"] for way in streets["roads"])
    names += "".join(trip["via"] for trip in transit["trips"])
    names += "".join(station["name"] for station in transit["stops"])
    names += "".join(p["name"] for p in city["points"])
    names += "".join(p.get("station", "") + "".join(p.get("lines", [])) for p in city["points"])
    names += "".join((m.get("name") or "") for m in road["markers"])
    chars = sorted(set(SYSTEM + names + "".join(chr(i) for i in range(32, 127))) - {"\n", "\r", "\t"})
    font = ImageFont.truetype(str(ROOT / "Type/Pretendard-Bold.otf"), 56)
    image = Image.new("RGBA", (COLS * SIZE, COLS * SIZE), (255, 255, 255, 0))
    draw = ImageDraw.Draw(image)
    widths = []

    if len(chars) > COLS * COLS:
        raise RuntimeError("Increase atlas capacity")

    for index, char in enumerate(chars):
        x = index % COLS * SIZE + SIZE // 2
        y = index // COLS * SIZE + SIZE // 2
        draw.text((x, y), char, font=font, anchor="mm", fill="white")
        widths.append(round(font.getlength(char) / SIZE, 4))

    payload = {"columns": COLS, "chars": "".join(chars), "advances": widths}
    (ROOT / "Type/Atlas.json").write_text(json.dumps(payload, ensure_ascii=False), encoding="utf-8")
    image.save(ROOT / "Type/Glyphs.png")

    print(len(chars), "glyphs")


if __name__ == "__main__":
    main()
