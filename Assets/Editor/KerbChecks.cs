using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class KerbChecks
    {
        static void CheckPassengerRoutes(Ground ground, KerbPlan plan, Action<bool, string> expect)
        {
            int visits = 0;
            int conflicts = 0;
            int ranks = 0;
            int roofs = 0;

            foreach (var area in ground.Guides.serviceAreas)
            {
                if (!area.pickup)
                {
                    continue;
                }

                visits++;

                if (!string.IsNullOrEmpty(area.rank))
                {
                    ranks++;
                    roofs += area.shelter ? 1 : 0;

                    float length = area.shelter ? 1.68f : .2f;
                    float width = area.shelter ? .88f : .2f;

                    for (int end = -1; end <= 1; end++)
                    {
                        for (int edge = -1; edge <= 1; edge++)
                        {
                            var right = Plan.Right(area.Along);
                            var p = area.RankCenter + right * (edge * width) + area.Along * (end * length);
                            bool clear = !ground.Paved(p) && !plan.InsideBuilding(p) &&
                                !plan.BlocksFootpath(p) && !ground.NearCrosswalk(p, 5);

                            expect(clear, $"Keep rank {area.rank} off the road and walkways at {p}");
                        }
                    }
                }

                for (int i = 0; i <= 64; i++)
                {
                    var p = Vector2.Lerp(area.Access, area.walk.Position, i / 64f);

                    if (ground.Paved(p) || plan.InsideBuilding(p) || !plan.BlocksFootpath(p))
                    {
                        conflicts++;

                        break;
                    }
                }
            }

            expect(ranks == 9 && roofs == 7, $"Rank furniture {ranks}, roofs {roofs}");
            expect(visits >= 25 && conflicts == 0, $"Passenger walks {visits}, conflicts {conflicts}");
        }

        static void CheckBikes(Ground ground, KerbPlan plan, Action<bool, string> expect)
        {
            var stations = new HashSet<int>();
            int total = 0;
            int collisions = 0;
            float maximum = 0;

            foreach (var row in plan.bikeRows)
            {
                var station = row.station;
                var middle = (row.At(0) + row.At(row.count - 1)) * .5f;
                var pin = new Vector2(station.x, station.z);

                maximum = Mathf.Max(maximum, (middle - pin).magnitude);
                total += row.count;

                expect(stations.Add(station.id) && row.count >= 3 && row.count <= station.capacity,
                    $"Physical rack capacity at rental {station.id}");

                for (int i = 0; i < row.count; i++)
                {
                    for (int j = -4; j <= 4; j++)
                    {
                        var point = row.At(i) + row.Axis * (.215f * j);

                        if (ground.Paved(point) || plan.BoardingZone(point) || plan.InsideBuilding(point) ||
                            plan.BlocksFootpath(point) || ground.NearCrosswalk(point, 2.5f))
                        {
                            collisions++;
                        }
                    }
                }
            }

            expect(collisions == 0 && maximum <= 13 && stations.Contains(2369),
                $"Rental clearance at Seolleung Tower, {collisions} conflicts, largest move {maximum:F1}m");

            expect(stations.Count >= 53 && total >= 550, $"Bicycle stations {stations.Count}, docks {total}");
        }

        static void CheckSupports(Ground ground, KerbPlan plan, Action<bool, string> expect)
        {
            int total = 0;
            int shifted = 0;
            int collisions = 0;
            bool palace = false;
            float largest = 0;

            foreach (var arm in ground.Road.markers)
            {
                if (arm.layer != "arm")
                {
                    continue;
                }

                var position = plan.Support(arm);
                float distance = Vector2.Distance(arm.Position, position);
                bool clear = !ground.Paved(position) && !plan.InsideBuilding(position) &&
                    !plan.BoardingZone(position) && !ground.NearCrosswalk(position, 1.65f);

                for (int i = 0; i < 8; i++)
                {
                    Vector2 test = position + Plan.Forward(i * Mathf.PI / 4) * .26f;

                    if (ground.Paved(test))
                    {
                        clear = false;
                    }
                }

                if (arm.id == "03-0000001897")
                {
                    palace = clear && distance < 5.6f;
                }

                if (distance > .01f)
                {
                    shifted++;
                }

                if (!clear)
                {
                    collisions++;
                }

                largest = Mathf.Max(largest, distance);
                total++;
            }

            int supplements = 0;

            foreach (var post in plan.walkSupports)
            {
                if (ground.Paved(post) || plan.InsideBuilding(post) ||
                    plan.BoardingZone(post) || ground.NearCrosswalk(post, 1.65f))
                {
                    collisions++;
                }

                supplements++;
            }

            expect(supplements > 65, $"Plan supplementary pedestrian poles ({supplements})");
            expect(palace, "Signal beside the royal tombs stays behind the kerb");
            expect(collisions == 0 && total > 630,
                $"Signal supports {total}, {shifted} moved, maximum {largest:F2}m, {collisions} in conflict");
        }

        static void CheckLandings(Ground ground, City city, Action<bool, string> expect)
        {
            int walls = 0;
            int buried = 0;
            int shops = 0;
            int anchors = 0;

            foreach (var site in city.buildings)
            {
                var profile = new BuildingProfile(site);

                if (site.id == 1422991805 || site.id == 474638406)
                {
                    bool main = site.id == 474638406;

                    if (profile.Landmark != TowerStyle.None &&
                        profile.Storeys == (main ? 9 : 7) &&
                        Mathf.Abs(profile.Metres - (main ? 40.8f : 28.34f)) < .01f)
                    {
                        anchors++;
                    }
                }

                if (profile.Plinth <= 0 || profile.Landmark != TowerStyle.None)
                {
                    continue;
                }

                var levels = new BuildingLevels(ground, site, profile);
                float soffit = levels.Soffit;
                float minimum = profile.Homes ? 2.44f : 3.35f;

                if (profile.Shops)
                {
                    shops++;
                }

                for (int i = 0; i < site.p.Length; i++)
                {
                    var a = site.p[i].Position;
                    var b = site.p[(i + 1) % site.p.Length].Position;
                    float span = Vector2.Distance(a, b);

                    if (span < 4)
                    {
                        continue;
                    }

                    walls++;

                    for (float distance = 0; distance < span; distance += 1.1f)
                    {
                        var point = Vector2.Lerp(a, b, distance / span);
                        float height = soffit - ground.Height(point) - .136f;

                        if (height < minimum)
                        {
                            buried++;
                            break;
                        }
                    }
                }
            }

            expect(anchors == 2, $"Hanti department store main hall and annexe {anchors}/2");
            expect(walls > 20000 && shops > 1500 && buried == 0,
                $"Hillside clearance {walls} facades, {shops} shop buildings, {buried} buried");
        }

        static void CheckRearClearance(Action<bool, string> expect)
        {
            var drive = new Vehicle();
            var meter = RearClearance.Empty;
            float gap = Vehicle.HalfLength + 2.36f;

            drive.Place(Vector2.zero, 0, true);
            meter.Check(drive, Vector2.up * gap, Vector2.up, 2.36f, .92f);

            expect(meter.SoundLevel == 0, "A car in front should not trigger the reversing alert");

            meter.Check(drive, Vector2.down * (gap + 1.12f), Vector2.down, 2.36f, .92f);
            expect(Mathf.Abs(meter.Nearest - 1.12f) < .01f && meter.SoundLevel == 1,
                "Rear bumper gap with an approaching car");

            meter = RearClearance.Empty;
            meter.Check(drive, new Vector2(.88f, -Vehicle.HalfLength - .42f), Vector2.up, .19f, .2f);

            expect(meter.Right < .25f && meter.Left > 1 && meter.SoundLevel == 4,
                "Close warning remains on the correct side of the mirrored picture");

            meter = RearClearance.Empty;
            meter.Check(drive, Vector2.down * (Vehicle.HalfLength + .87f + .66f), Vector2.left, 2.4f, .87f);

            expect(Mathf.Abs(meter.Middle - .66f) < .01f && meter.SoundLevel == 2,
                "Use the width of a passing car across the rear view");
        }

        static void CheckReversing(Action<bool, string> expect)
        {
            foreach (float steer in new[] { -1f, -.55f, -.01f, 0, .01f, .55f, 1 })
            {
                var car = new Vehicle();
                var input = new Controls { steer = steer, gas = .08f };
                float error = 0;

                car.Place(Vector2.zero, 0, true);
                car.ChangeDirection();

                for (int i = 0; i < 720 && car.Odometer < 4; i++)
                {
                    car.Step(input, 900, 0, Practice.StepSeconds);

                    for (int side = -1; side <= 1; side += 2)
                    {
                        float offset = side * Vehicle.Width * .5f;
                        var actual = car.Position - car.Forward * Vehicle.HalfLength + car.Right * offset;
                        var predicted = Vehicle.RearCorner(car.WheelAngle, car.Odometer, offset);

                        error = Mathf.Max(error, (predicted - actual).magnitude);
                    }
                }

                expect(car.Odometer >= 4 && error < .004f,
                    $"Reverse display follows the bumper within 4 mm. Steering {steer}, error {error:F5} m");
            }
        }

        internal static void CheckParking(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var marked = ground.Parking;
            var light = new ParkingSession(marked, TrafficDensity.Light, 3157);
            var busy = new ParkingSession(marked, TrafficDensity.Busy, 3157);
            var repeat = new ParkingSession(marked, TrafficDensity.Busy, 3157);
            var available = new HashSet<int>();
            int occupied = 0;
            int quiet = 0;
            int denied = 0;
            int failures = 0;

            foreach (var space in marked.Spaces)
            {
                user.Place(space.Point, Plan.Heading(space.Axis));

                bool filled = busy.Occupied(space, out var car);
                bool match = repeat.Occupied(space, out var replay);

                quiet += light.Occupied(space, out _) ? 1 : 0;
                occupied += filled ? 1 : 0;

                if (filled != match || car.slot != replay.slot || car.position != replay.position ||
                    busy.Contact(user) != filled || !ground.Fits(user.Position, user.Forward))
                {
                    failures++;
                }

                if (filled)
                {
                    if (busy.InSpace(user) != null || !marked.Visible(car.position).Contains(space))
                    {
                        failures++;
                    }

                    user.Place(car.position - Plan.Right(car.forward) * (2.7f * space.side), Plan.Heading(car.forward));

                    if (busy.Contact(user))
                    {
                        failures++;
                    }

                    continue;
                }

                if (space.reserved)
                {
                    denied++;
                }
                else
                {
                    available.Add(space.lot);
                }

                if (busy.InSpace(user) != space)
                {
                    failures++;
                }

                user.Place(space.Point, Plan.Heading(space.Axis) + .28f);

                if (busy.InSpace(user) != null)
                {
                    failures++;
                }
            }

            expect(denied == 1 && available.Count == 6 && failures == 0,
                $"Parking {marked.Spaces.Length} stalls with {failures} conflicts, {available.Count} open groups");
            CheckReversing(expect);
            CheckRearClearance(expect);

            expect(occupied > quiet && quiet > 26,
                $"Parking occupancy {quiet} light and {occupied} busy, stable per seed");
        }

        internal static void CheckAlleyLights(Ground ground, KerbPlan plan, Action<bool, string> expect)
        {
            var lights = new AlleyLighting(ground, plan).Place();
            var nearby = new FacilityIndex<Vector2>(16);
            int overlapping = 0;
            int obstructed = 0;
            int parking = 0;

            foreach (var site in lights)
            {
                var foot = site.foot;
                var axis = Plan.Right(site.facing) * .19f;

                if (ground.Paved(foot) || ground.Paved(foot + axis) || ground.Paved(foot - axis) ||
                    ground.Paved(foot + site.facing * .19f) ||
                    !ground.Paved(foot + site.facing * 1.84f) ||
                    plan.InsideBuilding(foot) || plan.BlocksFootpath(foot) ||
                    plan.BoardingZone(foot) || ground.NearCrosswalk(foot, 1.8f))
                {
                    obstructed++;
                }

                foreach (var bay in ground.Parking.Spaces)
                {
                    Vector2 delta = foot - bay.Point;

                    if (Mathf.Abs(Vector2.Dot(delta, bay.Axis)) < bay.length * .5f + .11f &&
                        Mathf.Abs(Vector2.Dot(delta, bay.Outward)) < bay.width * .5f + .11f)
                    {
                        parking++;
                    }
                }

                foreach (var other in nearby.At(foot))
                {
                    if ((other - foot).sqrMagnitude < 10 * 10)
                    {
                        overlapping++;
                    }
                }

                nearby.Add(foot, foot, foot, 10);
            }

            Directory.CreateDirectory("Artifacts");

            using (var csv = new StreamWriter("Artifacts/AlleyLights.csv"))
            {
                foreach (var site in lights)
                {
                    csv.WriteLine(FormattableString.Invariant(
                        $"{site.foot.x:F2},{site.foot.y:F2},{site.facing.x:F3},{site.facing.y:F3}"));
                }
            }

            expect(lights.Count > 2400 && lights.Count < 8000,
                $"Alley light placements on local ways {lights.Count}");
            expect(parking == 0, $"Alley poles inside bays {parking}");
            expect(overlapping == 0 && obstructed == 0,
                $"Alley light conflicts {overlapping} close pairs, {obstructed} blocked sites");
        }

        public static void Run(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var city = City.Source();
            var plan = new KerbPlan(ground, junctions, city);
            var exits = new HashSet<string>();
            int localStops = 0;
            int stairs = 0;
            float maxShift = 0;

            int booths = plan.parking.FindAll(x => x.kind == ParkingFixtureKind.Booth).Count;
            int meters = plan.parking.FindAll(x => x.kind == ParkingFixtureKind.Meter).Count;
            int boards = plan.parking.FindAll(x => x.kind == ParkingFixtureKind.Board).Count;

            expect(booths == 2 && meters >= 6 && boards >= 1,
                $"Parking fixtures {booths} booths, {meters} pay stations, {boards} signs");

            StationChecks.Run(ground, plan, new ConcoursePlan(ground, city, plan), expect);
            CheckPassengerRoutes(ground, plan, expect);
            CheckSupports(ground, plan, expect);
            CheckLandings(ground, city, expect);
            CheckParking(ground, expect);
            CheckAlleyLights(ground, plan, expect);

            foreach (var fixture in plan.landmarks)
            {
                var item = fixture.item;
                var p = fixture.position;
                var right = Plan.Right(fixture.forward);
                bool clear = !ground.Paved(p) && !plan.BoardingZone(p) &&
                    !plan.InsideBuilding(p) && !ground.Paved(p - right * .39f);

                expect(clear, $"Clear footway for {item.station} {item.name} at {p.x:F1},{p.y:F1}");

                if (item.kind == "bus_stop")
                {
                    localStops++;

                    continue;
                }

                string code = $"{item.station} {item.name}";
                float shift = (p - fixture.reference).magnitude;

                maxShift = Mathf.Max(maxShift, shift);

                expect(item.kind == "subway_entrance" && !string.IsNullOrEmpty(item.station) &&
                    item.lines.Length > 0 && exits.Add(code), $"Unique numbered exit for {code}");

                if (fixture.stairs > 0)
                {
                    stairs++;
                }
            }

            CheckBikes(ground, plan, expect);

            int mapped = 0;
            int conflict = 0;

            foreach (var tree in plan.trees)
            {
                var p = tree.position;

                if (tree.shift < .01f)
                {
                    mapped++;
                }

                if (tree.shift > 2.12f || plan.BlocksFootpath(p) || plan.BoardingZone(p) ||
                    ground.Paved(p) || plan.InsideBuilding(p))
                {
                    conflict++;
                }
            }

            // Regression floor on this snapshot. A source point on our
            // carriageway cannot be used as an unchanged placement.
            expect(conflict == 0 && mapped > 3550 && plan.trees.Count > 5080,
                $"Surveyed trees {mapped} unchanged, {plan.trees.Count} placed, {conflict} in conflict");

            bool panels = true;

            foreach (var station in ground.Transit.stops)
            {
                var post = station.SignPost;

                for (int index = 0; index < station.lines.Length; index++)
                {
                    var label = station.LabelOffset(index);

                    panels &= Mathf.Abs(label.x) + .191f < station.BoardWidth * .5f &&
                        label.y - .105f > -.88f && label.y + .105f < .26f;
                }

                bool supported = true;

                for (int i = -5; i <= 5; i++)
                {
                    supported &= !ground.Paved(post + station.Right * (i * .1f));
                }

                expect(supported, $"Sign above platform at {station.id}");
            }

            expect(exits.Count == 66 && maxShift < 3, $"Station exits {exits.Count}/66, largest move {maxShift:F2}m");
            expect(localStops > 150, $"Additional bus shelters {localStops}");
            expect(stairs >= 55, $"Clear staircases {stairs}");
            expect(panels, "All directions and service numbers inside each sign");
        }
    }
}
