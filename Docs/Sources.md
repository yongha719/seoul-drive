# 도로·교통 자료와 적용 범위

2026-12-16 기준. 이번 실행판은 강남역·역삼역·선릉역 주변 2,056 × 3,500m 구역을 다룬다. 출발지 8곳과 그 사이의 교차로·골목을 연결했다. 지도·신호·교통은 여러 시점의 관측을 조합했다. 실제 도로와의 차이는 [교통 비교](Traffic.md), [골목 정차](CurbActivity.md), [확장 구조](Architecture.md)에 기록했다. 원자료의 파일 크기와 SHA-256은 [입력 목록](SourceFiles.csv)을 참조한다.

## 서울특별시 시설물과 높이

[차선 OA-15537](https://data.seoul.go.kr/dataList/OA-15537/S/1/datasetView.do) · [교차로 OA-15534](https://data.seoul.go.kr/dataList/OA-15534/S/1/datasetView.do) · [신호등 OA-15546](https://data.seoul.go.kr/dataList/OA-15546/S/1/datasetView.do) · [방향표시 OA-15536](https://data.seoul.go.kr/dataList/OA-15536/S/1/datasetView.do) · [노면 문자 OA-15535](https://data.seoul.go.kr/dataList/OA-15535/S/1/datasetView.do) · [횡단보도 OA-15554](https://data.seoul.go.kr/dataList/OA-15554/S/1/datasetView.do) · [횡단보도예고 OA-15542](https://data.seoul.go.kr/dataList/OA-15542/S/1/datasetView.do) · [안전지대 OA-15533](https://data.seoul.go.kr/dataList/OA-15533/S/1/datasetView.do) · [안전표지 OA-15540](https://data.seoul.go.kr/dataList/OA-15540/S/1/datasetView.do) · [경사도·표고점 OA-22241](https://data.seoul.go.kr/dataList/OA-22241/F/1/datasetView.do) · [가로수](https://data.seoul.go.kr/dataList/OA-22904/S/1/datasetView.do) · [건축물](https://data.seoul.go.kr/dataList/OA-22424/S/1/datasetView.do).

- 단위는 미터다. EPSG 5186 평면에서 강남역 부근 (202447.37, 544280.35)을 원점으로 놓고 선릉역 부근 (204330.78, 545007.44) 방향을 +Z로 돌렸다. 동쪽으로 주행할 때 오른쪽이 +X, 높이가 +Y다.
- 차선과 도색의 선형을 자르고 연결해 14,382개 조각을 렌더링한다. 도색이 끊기거나 교차로 안에서 진행 방향이 갈라지는 구간은 차선 사이와 연결 차로를 보간한다. 연석, 중앙분리대, 차로 중심과 표지는 추정한 곳이 있다. 도로 소스의 기준 시점이 달라 현행 표시와 차이가 날 수 있다.
- 표고점은 EPSG 5174에서 5186으로 변환했다. 주도로와 순환로 표본은 [Elevation.json](Elevation.json)에 있다. 골목을 포함한 노면 높이와 [경사](Gradients.csv)를 구동·제동과 차체 기울기에 쓴다. [방지턱](Humps.csv)과 [포장 변경](Resurfacing.csv)도 별도로 다룬다. 작은 요철과 차로마다의 횡단 경사는 추정이다.
- [주차 자료](Kerb.md), [조명과 야간 배치](Lighting.md), [건물 대조](BuildingRegister.csv), [상가 구성](TenantMix.csv)에서 개별 근거를 확인할 수 있다. 건물의 외장재와 저층 상가·간판은 절차적으로 생성했다.

## 건물과 길

© [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) · [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/). [Geofabrik 대한민국 추출 자료](https://download.geofabrik.de/asia/south-korea.html)에서 2026-12-13 자료를 사용했다. 이 작업에 쓴 korea.osm.pbf의 MD5는 ec9588ee22bb78661270b4f6c1c5daac이다.

- 도로와 건물, 역 출입구, 정류장을 골라 구역 좌표계로 바꾸고 차선과 보행 경로, 주차 접근 구간에 맞췄다. 실제 주차 가능 여부와 출입 제한은 다를 수 있다. 소스의 `Assets/Editor/GeometrySource`에 City.json, Walkways.json, District.json, Blocks.json을, `Assets/Resources/Route`에 Neighborhood.json, Parking.json을 둔다. 이 가공 데이터베이스를 ODbL 1.0으로 제공하며 Windows 압축판에는 `DataNotes` 폴더에 동일한 JSON을 넣었다.
- [TOPIS 관측량과 C-ITS 신호 이력](Traffic.md)을 사용했다. [서울시 교통량 조사 지점 사진](https://news.seoul.go.kr/traffic/files/2012/02/69d34047ac4672.03505363.pdf#page=157), 카카오맵의 [선릉역 앞](https://map.kakao.com/link/map/선릉역앞,37.504600,127.049224)과 [역삼역 서쪽](https://map.kakao.com/link/map/역삼역%20서측,37.5005885,127.0362924) 거리 모습, [도로 주행 영상](https://www.youtube.com/watch?v=1H4dkZXuCmQ&t=1222s)은 배치와 인상을 대조하는 참고 자료다. 원본 지도·사진·영상을 실행판에 넣지 않았다. 내비게이션 서비스의 실시간 교통망과 연결하지 않는다.

## 가공 순서

일반 Unity 빌드에는 이번에 가공한 파일이 포함돼 있다. 구역을 바꿀 때에는 원자료를 별도로 준비해야 한다. 다음은 도구 간 의존 관계다. 동일한 원자료 없이 전체를 자동으로 재생성하는 명령은 제공하지 않는다.

1. `Tools/region.py`의 좌표 범위와 `corridor.py`의 축을 정하고 시설물, 높이와 OSM 도로를 자른다. `district.py`, `buildings.py`, `sidewalks.py`로 도로·건물·보행 공간을 맞춘다.
2. `make_map.py`와 `navigator.py`로 노면과 경로 색인을 만들고 `lanes.py`, `blocks.py`와 `curb_activity.py`에서 차로와 정차 지점을 검사한다. `commute.py`, `signal_history.py`, `signal_programs.py`에서 시간대별 수요와 신호를 가공한다.
3. 차량과 보행자 편집본은 `Models/SeoulFleet.blend`와 `Models/StreetLife.blend`에 있다. Unity의 Test와 Build는 가공된 배경과 게임용 차량 메시를 읽는다. [빌드와 검증](Validation.md)을 참조한다.

## 제작 재료와 소리

차량과 이륜차는 Blender에서 제작했다. 사람은 [MPFB 라이선스](https://github.com/makehumancommunity/mpfb2/blob/master/LICENSE.md)와 [MakeHuman 기본 자산](https://static.makehumancommunity.org/assets/assetpacks/makehuman_system_assets.html)을 참고해 제작했다. 가솔린과 디젤 소리는 [Ciric와 Milivojčević의 엔진 녹음](https://doi.org/10.5281/zenodo.18777405)을 필터링하고 재표본화해 재생 속도와 음량을 조절한다. 원본 파일명과 CC BY 4.0 저작자 표시는 [Credits.txt](Credits.txt)에 있다.

## 표면 재질과 글꼴

- [Poly Haven CC0](https://polyhaven.com/license)에서 [asphalt_floor](https://polyhaven.com/a/asphalt_floor), [asphalt_02](https://polyhaven.com/a/asphalt_02), [pavement_03](https://polyhaven.com/a/pavement_03), [concrete_wall_004](https://polyhaven.com/a/concrete_wall_004), [bark_willow_02](https://polyhaven.com/a/bark_willow_02), [tree_small_02](https://polyhaven.com/a/tree_small_02)의 잎 텍스처, [kloppenheim_03](https://polyhaven.com/a/kloppenheim_03) 환경광을 사용했다.
- [Pretendard 1.3.9](https://github.com/orioncactus/pretendard/tree/v1.3.9) Regular와 Bold 및 도로용 글리프 아틀라스를 사용했다. SIL Open Font License 1.1 전문은 Pretendard-OFL.txt에 있다.
- 비교 참고용으로 [서울연구원 테헤란로 기록](https://data.si.re.kr/photo/06A07511Db22000), [강남구 사진기록](https://www.gangnam.go.kr/board/photoarchives/5973/view.do?mid=pressroom03)을 확인했다. 원본 사진은 실행 파일에 넣지 않았다.

추가 하늘 환경에는 Poly Haven의 [Qwantani Dawn](https://polyhaven.com/a/qwantani_dawn_puresky), [Dusk](https://polyhaven.com/a/qwantani_dusk_1_puresky), [Sunset](https://polyhaven.com/a/qwantani_sunset_puresky)을 사용했다.

## 휠

Windows [DirectInput 조건 효과](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/ee416601%28v%3Dvs.85%29)를 사용하는 자체 플러그인이다. 지원되는 경우 스프링과 댐퍼를 사용한다. Logitech 공식 SDK나 [TRUEFORCE](https://www.logitechg.com/en-us/discover/learn/what-is-trueforce)를 포함하지 않는다. 실제 휠에서 입력 범위와 체감 힘은 별도 확인이 필요하다.
