using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            sealed class MapLabel
            {
                internal RectTransform marker;
                internal Image background;
                internal Text title;
                internal Vector2 point;
                internal int width;
                internal bool detail;
                internal Rect hit;
            }

            readonly List<MapLabel> parkingLabels = new List<MapLabel>();
            Image parkingToggle;
            bool parkingOn;

            readonly List<MapLabel> places = new List<MapLabel>();
            readonly List<MapLabel> origins = new List<MapLabel>();
            readonly List<Rect> captions = new List<Rect>(48);
            static readonly int[] Above = { 46, 60, -12, -30, 83, -57 };
            static readonly int[] Below = { -12, -30, 46, 60, -57, 83 };

            MapLabel Marker(string title, Vector2 point, bool detail, bool origin, bool parking = false)
            {
                var tag = Rect(viewport, title, 0, 0, 2, 2);
                int width = parking ? 127 : title.Length * 16 + (origin ? 38 : 25);
                int diameter = origin ? 14 : 8;

                Dot(tag, -diameter / 2, -diameter / 2, diameter, parking ? 0x5eafff : detail ? Hint : Accent);

                var card = Card(tag, -width / 2, 0, width, 30, Black, .89f);
                var caption = Label(
                    card.transform, title, 0, 0, width, 30, 16, detail ? Hint : White, true, Middle
                );

                return new MapLabel
                {
                    marker = tag,
                    background = card,
                    title = caption,
                    point = point,
                    width = width,
                    detail = detail,
                };
            }

            void AddPlace(string title, float x, float z, bool detail = false)
            {
                places.Add(Marker(title, new Vector2(x, z), detail, false));
            }

            void BuildOriginLabels()
            {
                foreach (var start in Departure.All)
                {
                    origins.Add(Marker(start.Title, start.Position, false, true));
                }
            }

            void BuildParkingLabels()
            {
                foreach (var lot in app.ground.Parking.Lots)
                {
                    var marker = Marker(lot.name + " 주차", lot.center, false, false, parking: true);

                    parkingLabels.Add(marker);
                }
            }

            void ToggleParking()
            {
                parkingOn = !parkingOn;
                mapWarning = "";
                UpdateMap();
            }

            ParkingSession MapParking => Planning ? proposal.Parking : sim.Traffic.Parking;

            void ReserveDots(List<MapLabel> labels)
            {
                foreach (var label in labels)
                {
                    var point = ChartFrame.Pixel(mapArea, label.point);

                    captions.Add(new Rect(point.x - 11, point.y - 11, 22, 22));
                }
            }

            void DrawParkingLabels()
            {
                bool show = parkingOn && MapNavigation.Free;
                var lots = app.ground.Parking.Lots;

                // At the district zoom a caption at 64-gil used to cover
                // the 69-gil point. Reserve every clickable anchor first.
                if (show)
                {
                    ReserveDots(parkingLabels);

                    if (Planning)
                    {
                        ReserveDots(origins);
                    }
                }

                for (int i = 0; i < parkingLabels.Count; i++)
                {
                    var label = parkingLabels[i];

                    if (show)
                    {
                        var lot = lots[i];
                        bool selected = MapNavigation.Guide.Target.Bay?.facility == lot;
                        int count = MapParking.Available(lot, MapCar, out _);
                        string name = lot.name.Replace("테헤란로", "");

                        label.title.text = $"P   {name}    {count}면";
                        label.background.color = Color(selected ? Orange : 0x1265a9);
                        label.title.color = Color(selected ? Black : White);
                    }

                    PlaceCaption(label, show, true);
                }
            }

            bool PickParking(Vector2 point)
            {
                if (!parkingOn)
                {
                    return false;
                }

                for (int i = 0; i < parkingLabels.Count; i++)
                {
                    var label = parkingLabels[i];

                    if (!label.marker.gameObject.activeSelf)
                    {
                        continue;
                    }

                    var offset = label.marker.anchoredPosition - point;

                    if (!label.hit.Contains(point) && offset.sqrMagnitude > 11 * 11)
                    {
                        continue;
                    }

                    var lot = app.ground.Parking.Lots[i];

                    if (MapParking.Available(lot, MapCar, out var bay) > 0)
                    {
                        PointToRoad(new RouteTarget(bay));
                    }

                    return true;
                }

                return false;
            }

            bool PickOrigin(Vector2 point)
            {
                for (int i = 0; i < origins.Count; i++)
                {
                    var origin = origins[i];

                    if (!origin.marker.gameObject.activeSelf)
                    {
                        continue;
                    }

                    if (!origin.hit.Contains(point) && (origin.marker.anchoredPosition - point).sqrMagnitude > 16 * 16)
                    {
                        continue;
                    }

                    bool kept = proposal.Choose(i);

                    mapWarning = kept ? "" : "새 출발지에서 길을 찾지 못했습니다. 다른 목적지를 선택해 주세요.";
                    UpdateMap();

                    return true;
                }

                return false;
            }

            bool IsFree(Rect area)
            {
                if (area.xMin < 0 || area.xMax > MapWidth || area.yMax > 0 || area.yMin < -MapHeight)
                {
                    return false;
                }

                foreach (var prior in captions)
                {
                    if (area.Overlaps(prior))
                    {
                        return false;
                    }
                }

                return true;
            }

            void PlaceCaption(MapLabel label, bool show, bool origin)
            {
                var p = ChartFrame.Pixel(mapArea, label.point);

                show &= p.x >= 4 && p.x <= MapWidth - 4 && p.y < -4 && p.y > -MapHeight + 4;
                Set(label.marker, show);

                if (!show)
                {
                    return;
                }

                label.marker.anchoredPosition = p;
                label.hit = default;
                float width = label.width + 6;

                foreach (int distance in label.detail ? Below : Above)
                {
                    var area = new Rect(p.x - width * .5f, p.y + distance - 32, width, 34);

                    if (!IsFree(area))
                    {
                        continue;
                    }

                    label.hit = area;
                    captions.Add(area);
                    label.background.rectTransform.anchoredPosition = new Vector2(-label.width * .5f, distance);
                    label.background.gameObject.SetActive(true);

                    return;
                }

                label.background.gameObject.SetActive(false);
                Set(label.marker, origin);
            }

            void DrawMapLabels(Vector2 driver, Vector2 destination, bool pinned)
            {
                captions.Clear();
                captions.Add(new Rect(driver.x - 23, driver.y - 23, 46, 46));

                if (pinned)
                {
                    captions.Add(new Rect(destination.x - 17, destination.y - 17, 34, 34));
                }

                DrawParkingLabels();

                for (int i = 0; i < origins.Count; i++)
                {
                    var origin = origins[i];
                    bool selected = Planning && proposal.Start == i;

                    origin.background.color = Color(selected ? Accent : 0x13585d);
                    origin.title.color = Color(selected ? Black : White);
                    PlaceCaption(origin, Planning, true);
                }

                foreach (var place in places)
                {
                    bool show = !place.detail || zoom >= 2;

                    if (show && Planning)
                    {
                        foreach (var origin in origins)
                        {
                            if (origin.title.text == place.title.text)
                            {
                                show = false;

                                break;
                            }
                        }
                    }

                    PlaceCaption(place, show, false);
                }
            }
        }
    }
}
