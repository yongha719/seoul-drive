# 서울 주행 연습의 도로와 자료

테헤란로 강남역 동쪽부터 포스코사거리 방면, 선릉역 남쪽의 선릉로·역삼로·언주로 한 블록이 주행 범위다. 동서 방향 두 코스는 같은 도로를 반대 방향에서 달린다. 개별 숫자는 2026년 12월 14일 작업본의 추출 결과다.

## 서울특별시 열린데이터광장

| 사용 자료 | 적용한 내용과 한계 |
|---|---|
| [차선 OA-15537](https://data.seoul.go.kr/dataList/OA-15537/S/1/datasetView.do) | A058_L 선형을 도로 범위에서 잘라 1,066조각을 만들었다. SHP 압축 파일 내부 날짜는 2021-08-09다. 2026-12-01 CSV의 관리 번호와 대분류·세분류가 일치하는 조각은 1,018개다. 나머지 48개에도 기존 형상을 사용했다. |
| [교차로 OA-15534](https://data.seoul.go.kr/dataList/OA-15534/S/1/datasetView.do) · [신호등 OA-15546](https://data.seoul.go.kr/dataList/OA-15546/S/1/datasetView.do) | 교차로 후보 25건, 부착대 선형 179건을 추출했다. 시뮬레이션은 16개 신호 지점의 48개 진입 방향을 제어한다. 47개 진입 방향은 차선 자료의 정지선에 맞췄으며 1개는 위치를 가정했다. |
| [방향표시 OA-15536](https://data.seoul.go.kr/dataList/OA-15536/S/1/datasetView.do) · [노면 문자 OA-15535](https://data.seoul.go.kr/dataList/OA-15535/S/1/datasetView.do) | 방향표시 607건, 문자 지점 244건을 추출했다. 방향표시 SHP 내부 날짜는 2026-09-17이다. |
| [횡단보도 OA-15554](https://data.seoul.go.kr/dataList/OA-15554/S/1/datasetView.do) · [횡단보도예고 OA-15542](https://data.seoul.go.kr/dataList/OA-15542/S/1/datasetView.do) | 횡단보도 99조각, 마름모 후보 216건을 추출했다. 횡단보도 A004_A 파일 내부 날짜는 2021-08-09다. |
| [안전지대 OA-15533](https://data.seoul.go.kr/dataList/OA-15533/S/1/datasetView.do) · [안전표지 OA-15540](https://data.seoul.go.kr/dataList/OA-15540/S/1/datasetView.do) | 안전지대 59조각과 표지 후보 574건을 추출했다. |
| [경사도·표고점 OA-22241](https://data.seoul.go.kr/dataList/OA-22241/F/1/datasetView.do) | N3P_F002 표고점 두 묶음에서 도로에 가까운 점들을 골라 종단을 보간했다. 파일 내부 날짜는 2025-03-18과 2022-06-03이다. |

표시한 파일 날짜는 현지 측량일과 다를 수 있다. 관리 번호와 분류의 일치는 현재 위치의 정확도를 보증하지 않는다. 위 건수는 가공된 데이터의 항목 수다. 화면에는 방향, 공간, 가시성에 맞춰 일부만 배치했고 신호를 볼 수 있도록 보조 신호등을 추가한 곳도 있다.

### 좌표와 높이

- 단위는 미터다. EPSG 5186 평면에서 강남역 부근 (202447.37, 544280.35)을 원점으로 놓고 선릉역 부근 (204330.78, 545007.44) 방향을 +Z로 돌렸다. 동쪽으로 주행할 때 오른쪽이 +X, 높이가 +Y다.
- 표고점은 EPSG 5174에서 5186으로 변환했다. 주도로와 순환로 세 변의 표본은 Elevation.json에 들어 있다. 높이 격자는 4m 간격이며 오르내리막의 중력 성분이 가속과 제동에 반영된다. 횡단 경사, 빗물받이와 작은 요철은 개별 실측하지 않았다.
- 차선을 따라 주행할 때 좌우 선까지의 거리를 사용한다. 선이 끊어지거나 갈라지는 구간의 주행 중심과 도로 폭, 연석, 중앙분리대, 회전 궤적은 모델링한 값이다. 교차로 신호 시간, 비보호 판단, 차량 수, 제한속도 구간과 표시 규칙은 연습용이다. 교통 관제 장치 또는 실시간 교통 자료와 연결하지 않는다.

### 차량 배치와 신호 연습

- 선릉로와 역삼로 등의 통과 차로가 분기하는 구간은 여러 단면에서 도색 사이의 중간 위치를 골라 연결했다. 그 위치를 기준으로 주변 차량이 차선에 맞춰 움직인다. 짧은 끊김, 교차로 안이나 도색의 방향이 애매한 곳은 보간한다. 주행 중 운전자에게 자동으로 조향을 가하는 기능은 없다.
- 선릉역 순환 코스는 [경찰청 우회전 안내](https://www.police.go.kr/user/bbs/BD_selectBbs.do?q_bbsCode=1007&q_bbscttSn=20260423182115036)를 참고했다. 직진 적색에서 정차한 뒤 교차로에 들어가면 실제 진행 방향이 우회전인지 확인한다. 횡단보도와 정지선의 위치 판정, 정차 인식에 쓰는 0.42초는 이 연습 환경에서 정한 기준이다. 우회전 전용 신호와 모든 보행자 보호 의무를 개별 재현하지 않는다.

## 건물, 정류장, 역 출입구

© [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) · [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/). [Geofabrik 대한민국 추출 자료](https://download.geofabrik.de/asia/south-korea.html)에서 2026-12-13 자료를 사용했다. 이 작업에 쓴 korea.osm.pbf의 MD5는 ec9588ee22bb78661270b4f6c1c5daac이다.

- City.json은 구역 안의 OSM 건물 외곽선과 건물명, 높이·층수, 정류장 및 역 출입구를 필터링하고 로컬 좌표로 바꾼 데이터다. 도로에서 325m 안쪽에 남긴 외곽선 4,549개 중 720개에 높이, 896개에 높이 또는 층수 태그가 있다. 35m 안쪽은 604개 중 330개에 높이 또는 층수가 있다. 나머지 높이와 건물의 창문, 저층 상점, 간판 외관은 추정·생성했다.
- 정류장 54곳과 지하철 출입구 28곳을 추출했다. 실제 노선별 버스 운행표를 사용하지 않는다. Walkways.json은 도로 가장자리에서 건물과 출입구 등을 제외한 보행자 이동 경로 83개다.
- 가공한 데이터베이스 City.json과 Walkways.json을 ODbL 1.0으로 제공한다. 실행판은 DataNotes, 소스는 Assets/Resources/Route에 원문 JSON을 담았다. 가공 과정은 Tools/buildings.py와 Tools/sidewalks.py에 있다.

## 표면 재질과 글꼴

- [Poly Haven CC0](https://polyhaven.com/license)에서 [asphalt_floor](https://polyhaven.com/a/asphalt_floor), [asphalt_02](https://polyhaven.com/a/asphalt_02), [pavement_03](https://polyhaven.com/a/pavement_03), [concrete_wall_004](https://polyhaven.com/a/concrete_wall_004), [bark_willow_02](https://polyhaven.com/a/bark_willow_02), [tree_small_02](https://polyhaven.com/a/tree_small_02)의 잎 텍스처, [kloppenheim_03](https://polyhaven.com/a/kloppenheim_03) 환경광을 사용했다.
- [Pretendard 1.3.9](https://github.com/orioncactus/pretendard/tree/v1.3.9) Regular와 Bold 및 도로용 글리프 아틀라스를 사용했다. SIL Open Font License 1.1 전문은 Pretendard-OFL.txt에 있다.
- 비교 참고용으로 [서울연구원 테헤란로 기록](https://data.si.re.kr/photo/06A07511Db22000), [강남구 사진기록](https://www.gangnam.go.kr/board/photoarchives/5973/view.do?mid=pressroom03)을 확인했다. 원본 사진은 실행 파일에 넣지 않았다.

## 휠

Windows [DirectInput 조건 효과](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/ee416601%28v%3Dvs.85%29)를 사용하는 자체 플러그인이다. 지원되는 경우 스프링과 댐퍼를 사용한다. Logitech 공식 SDK나 [TRUEFORCE](https://www.logitechg.com/en-us/discover/learn/what-is-trueforce)를 포함하지 않는다. 실제 휠에서 입력 범위와 체감 힘은 별도 확인이 필요하다.
