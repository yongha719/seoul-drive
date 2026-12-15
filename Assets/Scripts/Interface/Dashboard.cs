using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            const int Navy = 0x101a24;
            const int Black = 0x08111a;
            const int Surface = 0x1b2936;
            const int Border = 0x2d3f4b;
            const int White = 0xf4f8fa;
            const int Hint = 0x9fb2c2;
            const int Accent = 0x66ebca;
            const int Orange = 0xffb768;
            const int Red = 0xff8177;
            const TextAnchor Middle = TextAnchor.MiddleCenter;
            const TextAnchor End = TextAnchor.MiddleRight;
            const TextAnchor Start = TextAnchor.MiddleLeft;

            readonly DriveApp app;
            readonly Practice sim;
            readonly DriverInput input;
            readonly Canvas canvas;
            readonly CanvasScaler scaler;
            readonly RectTransform root;
            readonly RectTransform hud;
            readonly RectTransform shade;
            readonly RectTransform menu;
            readonly RectTransform courses, settings, wheelPage, report, help;
            readonly Sprite round;
            readonly Sprite circle;
            readonly Image[] tabs = new Image[4];
            readonly Text[] tabCaptions = new Text[4];
            readonly Text context, message, continueCaption;
            readonly Page[] sections = { Page.Courses, Page.Wheel, Page.Options, Page.Help };
            Preferences Prefs => app.options;
            Page Current => app.page;

            public Dashboard(DriveApp driverApp)
            {
                app = driverApp;
                sim = app.sim;
                input = app.input;
                round = Corners(48, 12);
                circle = Corners(96, 48);

                var gameObject = new GameObject("운전 안내", typeof(RectTransform));
                var events = new GameObject("입력", typeof(EventSystem), typeof(StandaloneInputModule));

                events.GetComponent<EventSystem>().sendNavigationEvents = false;
                gameObject.layer = 5;
                canvas = gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.pixelPerfect = true;
                scaler = gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1600, 900);
                gameObject.AddComponent<GraphicRaycaster>();

                if (app.validating)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = app.daylight.Eye;
                    canvas.planeDistance = .075f;
                }

                root = Rect(canvas.transform, "레이아웃", 0, 0, 1600, 900);
                root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
                root.anchoredPosition = Vector2.zero;
                hud = Rect(root, "안내", 0, 0, 1600, 900);
                BuildHud();
                BuildReview();
                shade = Block(root, -1600, -900, 4800, 2700, 0x010811, .58f).rectTransform;
                menu = Card(root, 208, 101, 1184, 698, Navy, .994f).rectTransform;
                var rail = Card(menu, 0, 0, 268, 698, 0x0b151f).rectTransform;

                Block(rail, 256, 0, 12, 698, 0x0b151f);
                Block(menu, 267, 0, 1, 698, Border);
                Mark(rail, 28, 36);
                Label(rail, "SEOUL DRIVE", 83, 34, 172, 24, 20, White, true);
                context = Label(rail, "", 84, 58, 161, 23, 14, Hint);
                string[] titles = { "주행 코스", "휠과 페달", "환경 설정", "조작과 자료" };

                for (int i = 0; i < tabs.Length; i++)
                {
                    int index = i;
                    int y = 124 + i * 61;

                    tabs[i] = Button(rail, 18, y, 232, 53, "", () => app.SetPage(sections[index]), 0x0b151f);
                    tabCaptions[i] = Label(tabs[i].transform, titles[i], 17, 0, 145, 52, 20, White, true);

                    if (i < 3)
                    {
                        Label(tabs[i].transform, $"F{i + 1}", 168, 0, 45, 52, 15, Hint, true, End);
                    }
                }

                Block(rail, 34, 384, 199, 1, Border);

                var restart = Button(rail, 18, 399, 232, 51, "", () => app.StartStage(sim.Nav.Route), 0x0b151f);

                Label(restart.transform, "처음부터", 17, 0, 138, 51, 18, Hint, true);
                Label(restart.transform, "Home", 148, 0, 65, 51, 15, Hint, true, End);

                var stop = Button(rail, 18, 452, 232, 51, "", () => Application.Quit(), 0x0b151f);

                Label(stop.transform, "종료", 17, 0, 138, 51, 18, Hint, true);
                message = Label(rail, "", 30, 515, 210, 76, 16, Orange);
                message.horizontalOverflow = HorizontalWrapMode.Wrap;
                var resume = Button(rail, 24, 618, 220, 56, "", ResumeOrRetry, Accent);

                continueCaption = Label(resume.transform, "계속하기", 19, 0, 130, 56, 20, Black, true);
                Label(resume.transform, "Enter", 132, 0, 69, 56, 15, 0x265349, true, End);

                courses = Content("주행 코스");
                settings = Content("환경 설정");
                wheelPage = Content("휠과 페달");
                help = Content("조작과 자료");
                report = Content("주행 기록");

                BuildCourses();
                BuildOptions();
                BuildWheel();
                BuildReport();
                BuildHelp();
                BuildMap();
                BuildDeparture();
            }

            void ResumeOrRetry()
            {
                if (Current == Page.Report)
                {
                    app.NextOrRetry();
                }
                else
                {
                    app.Continue();
                }
            }

            RectTransform Content(string name)
            {
                return Rect(menu, name, 311, 0, 831, 698);
            }

            void Mark(Transform parent, int x, int y)
            {
                var logo = Card(parent, x, y, 43, 43, Accent).rectTransform;

                Line(logo, 7, 35, 16, 8, 2.8f, Black);
                Line(logo, 36, 35, 27, 8, 2.8f, Black);
                Line(logo, 21, 35, 21, 24, 3, Black);
                Line(logo, 21, 18, 21, 10, 2, Black);
            }

            void Header(Transform parent, string title, string caption)
            {
                Label(parent, title, 0, 33, 824, 45, 34, White, true);
                Label(parent, caption, 0, 85, 824, 26, 18, Hint);
            }

            public void Show(Page next)
            {
                bool driving = next == Page.Driving || next == Page.Ready;

                hud.gameObject.SetActive(driving);
                bool overlay = !driving && next != Page.Review && next != Page.Preparing;

                departure.gameObject.SetActive(next == Page.Preparing);
                shade.gameObject.SetActive(overlay);
                menu.gameObject.SetActive(overlay && next != Page.Map);
                map.gameObject.SetActive(next == Page.Map);

                if (next == Page.Map)
                {
                    OpenMap();
                }

                review.gameObject.SetActive(next == Page.Review);
                courses.gameObject.SetActive(next == Page.Courses);
                settings.gameObject.SetActive(next == Page.Options);
                wheelPage.gameObject.SetActive(next == Page.Wheel);
                help.gameObject.SetActive(next == Page.Help);
                report.gameObject.SetActive(next == Page.Report);

                for (int i = 0; i < tabs.Length; i++)
                {
                    bool active = next == sections[i];

                    tabs[i].color = Color(active ? Surface : 0x0b151f);
                    tabCaptions[i].color = Color(active ? Accent : White);
                }

                if (next == Page.Courses)
                {
                    UpdateCourses();
                }
                else if (next == Page.Report)
                {
                    UpdateReport();
                }

                context.text = sim.Done ? "주행 종료" : sim.Duration == 0 ? "출발 준비" : "일시 정지";
                continueCaption.text = sim.Done ? "주행 기록" : sim.Duration == 0 ? "출발 준비" : "계속하기";

                if (next == Page.Report)
                {
                    string following = app.series.Comparing ? "다음 시간대" : "다음 구간";

                    continueCaption.text = app.OfferNext ? following : "다시 도전";
                }
            }

            public void Refresh()
            {
                scaler.matchWidthOrHeight = Screen.width * 9 >= Screen.height * 16 ? 1 : 0;
                message.text = app.prompt;

                if (app.InCar)
                {
                    UpdateHud();
                }
                else if (Current == Page.Wheel)
                {
                    UpdateWheel();
                }
                else if (Current == Page.Options)
                {
                    UpdateOptions();
                }
                else if (Current == Page.Review)
                {
                    RefreshReview();
                }
            }

            public void Hide()
            {
                root.gameObject.SetActive(false);
            }

            static Color Color(int hex, float alpha = 1)
            {
                return Surfaces.H(hex, alpha);
            }

            static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
            {
                var go = new GameObject(name, typeof(RectTransform));
                var t = (RectTransform)go.transform;

                go.layer = 5;
                t.SetParent(parent, false);
                t.anchorMin = t.anchorMax = t.pivot = new Vector2(0, 1);
                t.anchoredPosition = new Vector2(x, -y);
                t.sizeDelta = new Vector2(w, h);

                return t;
            }

            Image Block(Transform parent, float x, float y, float w, float h, int color, float alpha = 1)
            {
                var shape = Rect(parent, "면", x, y, w, h).gameObject.AddComponent<Image>();

                shape.color = Color(color, alpha);
                shape.raycastTarget = false;

                return shape;
            }

            Image Card(Transform parent, float x, float y, float w, float h, int color, float alpha = 1)
            {
                var image = Block(parent, x, y, w, h, color, alpha);

                image.sprite = round;
                image.type = Image.Type.Sliced;

                return image;
            }

            Image Dot(Transform parent, float x, float y, float diameter, int color)
            {
                var image = Block(parent, x, y, diameter, diameter, color);

                image.sprite = circle;

                return image;
            }

            void Line(Transform parent, float x, float y, float u, float v, float width, int color)
            {
                var delta = new Vector2(u - x, y - v);
                var line = Block(parent, x, y, delta.magnitude, width, color).rectTransform;

                line.pivot = new Vector2(0, .5f);
                line.anchoredPosition = new Vector2(x, -y);
                line.localEulerAngles = Vector3.forward * (Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            }

            Text Label(
                Transform parent, string text, float x, float y, float w, float h,
                int size, int color, bool bold = false, TextAnchor align = Start)
            {
                var label = Rect(parent, text == "" ? "표시" : text, x, y, w, h).gameObject.AddComponent<Text>();

                label.font = bold ? app.surfaces.bold : app.surfaces.regular;
                label.fontSize = size;
                label.alignment = align;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                label.color = Color(color);
                label.raycastTarget = false;
                label.supportRichText = false;
                label.text = text;

                return label;
            }

            Image Button(
                Transform parent, int x, int y, int w, int h, string text, Action click,
                int color = Surface, int ink = White, int font = 18)
            {
                var image = Card(parent, x, y, w, h, color);
                var button = image.gameObject.AddComponent<Button>();
                var colors = button.colors;

                image.raycastTarget = true;
                button.targetGraphic = image;
                colors.colorMultiplier = 1.36f;
                colors.normalColor = new Color(.735f, .735f, .735f, .735f);
                colors.selectedColor = colors.normalColor;
                colors.highlightedColor = new Color(.88f, .95f, 1, .735f);
                colors.pressedColor = new Color(.54f, .62f, .66f, .735f);
                colors.fadeDuration = .08f;
                button.colors = colors;
                button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                button.onClick.AddListener(() => click());

                if (!string.IsNullOrEmpty(text))
                {
                    Label(image.transform, text, 0, 0, w, h, font, ink, true, Middle);
                }

                return image;
            }

            static Sprite Corners(int size, int radius)
            {
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];

                for (int i = 0; i < pixels.Length; i++)
                {
                    float x = Mathf.Abs((i % size) + .5f - size * .5f);
                    float y = Mathf.Abs((i / size) + .5f - size * .5f);
                    float dx = Mathf.Max(0, x + radius - size * .5f);
                    float dy = Mathf.Max(0, y + radius - size * .5f);
                    float alpha = Mathf.Clamp01(radius + .5f - Mathf.Sqrt(dx * dx + dy * dy));

                    pixels[i] = new Color32(255, 255, 255, (byte)(alpha * 255));
                }

                texture.wrapMode = TextureWrapMode.Clamp;
                texture.SetPixels32(pixels);
                texture.Apply(false, true);

                return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100,
                    0, SpriteMeshType.FullRect, Vector4.one * radius);
            }
        }
    }
}
