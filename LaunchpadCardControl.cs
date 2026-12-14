using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace StageManagerWin
{
    /// <summary>
    /// Dedicated macOS Launchpad entry card on the Stage Manager strip.
    /// Does NOT consume any slot from MaxRecentStages.
    /// </summary>
    public class LaunchpadCardControl : UserControl
    {
        private readonly double _baseTiltAngle;
        private readonly AxisAngleRotation3D _rotation;
        private readonly ScaleTransform3D _scale3D;
        private readonly Border _cardBorder;
        private readonly Border _hoverGlow;

        private static readonly Brush CardBgBrush;
        private static readonly Brush CardBorderNormalBrush;
        private static readonly Brush CardBorderHoverBrush;
        private static readonly Brush HoverGlowBrush;
        private static readonly Brush SheenBrush;
        private static readonly Brush TitleBrush;
        private static readonly Brush SubTitleBrush;
        private static readonly DropShadowEffect CardShadowEffect;
        private static readonly MeshGeometry3D SharedQuadMesh;

        private static readonly Color[] TileColors = new Color[]
        {
            Color.FromRgb(255, 95, 86),
            Color.FromRgb(255, 189, 46),
            Color.FromRgb(46, 204, 113),
            Color.FromRgb(56, 178, 255),
            Color.FromRgb(124, 110, 255),
            Color.FromRgb(255, 110, 199),
            Color.FromRgb(255, 148, 77),
            Color.FromRgb(64, 224, 208),
            Color.FromRgb(162, 132, 255)
        };

        public event Action LaunchpadRequested;

        static LaunchpadCardControl()
        {
            CardBgBrush = new LinearGradientBrush(
                Color.FromArgb(228, 36, 44, 62),
                Color.FromArgb(236, 20, 25, 38),
                125);
            CardBgBrush.Freeze();

            CardBorderNormalBrush = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255));
            CardBorderNormalBrush.Freeze();

            CardBorderHoverBrush = new SolidColorBrush(Color.FromArgb(240, 130, 195, 255));
            CardBorderHoverBrush.Freeze();

            HoverGlowBrush = new RadialGradientBrush(
                Color.FromArgb(72, 110, 185, 255),
                Color.FromArgb(0, 110, 185, 255));
            HoverGlowBrush.Freeze();

            SheenBrush = new LinearGradientBrush(
                Color.FromArgb(46, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255),
                90);
            SheenBrush.Freeze();

            TitleBrush = new SolidColorBrush(Color.FromArgb(245, 244, 248, 255));
            TitleBrush.Freeze();

            SubTitleBrush = new SolidColorBrush(Color.FromArgb(175, 185, 204, 232));
            SubTitleBrush.Freeze();

            CardShadowEffect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 8,
                Opacity = 0.52,
                RenderingBias = RenderingBias.Performance
            };
            CardShadowEffect.Freeze();

            SharedQuadMesh = new MeshGeometry3D();
            SharedQuadMesh.Positions.Add(new Point3D(-0.92, 0.58, 0));
            SharedQuadMesh.Positions.Add(new Point3D(-0.92, -0.58, 0));
            SharedQuadMesh.Positions.Add(new Point3D(0.92, -0.58, 0));
            SharedQuadMesh.Positions.Add(new Point3D(0.92, 0.58, 0));
            SharedQuadMesh.TextureCoordinates.Add(new Point(0, 0));
            SharedQuadMesh.TextureCoordinates.Add(new Point(0, 1));
            SharedQuadMesh.TextureCoordinates.Add(new Point(1, 1));
            SharedQuadMesh.TextureCoordinates.Add(new Point(1, 0));
            SharedQuadMesh.TriangleIndices.Add(0);
            SharedQuadMesh.TriangleIndices.Add(1);
            SharedQuadMesh.TriangleIndices.Add(2);
            SharedQuadMesh.TriangleIndices.Add(0);
            SharedQuadMesh.TriangleIndices.Add(2);
            SharedQuadMesh.TriangleIndices.Add(3);
            SharedQuadMesh.Freeze();
        }

        public LaunchpadCardControl(double cardWidth, double cardHeight, double tiltAngle, double cornerRadius, bool isTopMode)
        {
            _baseTiltAngle = tiltAngle;

            Width = cardWidth;
            Height = cardHeight;
            Margin = isTopMode ? new Thickness(5, 4, 5, 4) : new Thickness(6, 5, 6, 5);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;

            double r = Math.Max(8.0, Math.Min(28.0, cornerRadius)) * 2.0;

            Grid cardVisualRoot = new Grid
            {
                Width = 560,
                Height = 352,
                Background = Brushes.Transparent
            };

            _cardBorder = new Border
            {
                Width = 512,
                Height = 312,
                CornerRadius = new CornerRadius(r),
                Background = CardBgBrush,
                BorderBrush = CardBorderNormalBrush,
                BorderThickness = new Thickness(2.6),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(16, 0, 0, 16),
                Effect = CardShadowEffect
            };

            RectangleGeometry clipGeo = new RectangleGeometry(new Rect(0, 0, 506, 306), Math.Max(8, r - 3), Math.Max(8, r - 3));
            clipGeo.Freeze();

            Grid frontContent = new Grid
            {
                Width = 506,
                Height = 306,
                Clip = clipGeo
            };

            _hoverGlow = new Border
            {
                Background = HoverGlowBrush,
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            frontContent.Children.Add(_hoverGlow);

            Border sheen = new Border
            {
                Background = SheenBrush,
                IsHitTestVisible = false
            };
            frontContent.Children.Add(sheen);

            // Center macOS Launchpad 3x3 colorful rounded-tile emblem + label
            StackPanel centerStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Border iconFrame = new Border
            {
                Width = 118,
                Height = 118,
                CornerRadius = new CornerRadius(28),
                Background = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)),
                BorderThickness = new Thickness(2),
                Padding = new Thickness(16),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 18)
            };

            System.Windows.Controls.Primitives.UniformGrid tileGrid = new System.Windows.Controls.Primitives.UniformGrid
            {
                Rows = 3,
                Columns = 3
            };
            for (int i = 0; i < 9; i++)
            {
                SolidColorBrush tileBrush = new SolidColorBrush(TileColors[i]);
                tileBrush.Freeze();
                Border tile = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = tileBrush,
                    Margin = new Thickness(4)
                };
                tileGrid.Children.Add(tile);
            }
            iconFrame.Child = tileGrid;
            centerStack.Children.Add(iconFrame);

            TextBlock titleText = new TextBlock
            {
                Text = "启动台",
                Foreground = TitleBrush,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 32,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            centerStack.Children.Add(titleText);

            TextBlock subText = new TextBlock
            {
                Text = "打开新应用",
                Foreground = SubTitleBrush,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };
            centerStack.Children.Add(subText);

            frontContent.Children.Add(centerStack);
            _cardBorder.Child = frontContent;
            cardVisualRoot.Children.Add(_cardBorder);

            Viewport3D viewport = new Viewport3D
            {
                IsHitTestVisible = true
            };
            viewport.Camera = new PerspectiveCamera
            {
                Position = new Point3D(0, 0, 3.05),
                LookDirection = new Vector3D(0, 0, -1),
                UpDirection = new Vector3D(0, 1, 0),
                FieldOfView = 35
            };

            ModelVisual3D lightVisual = new ModelVisual3D();
            lightVisual.Content = new AmbientLight(Colors.White);
            viewport.Children.Add(lightVisual);

            DiffuseMaterial mat = new DiffuseMaterial(Brushes.White);
            Viewport2DVisual3D.SetIsVisualHostMaterial(mat, true);

            Vector3D axis = isTopMode ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
            _rotation = new AxisAngleRotation3D(axis, _baseTiltAngle);
            _scale3D = new ScaleTransform3D(1.0, 1.0, 1.0);

            Transform3DGroup t3d = new Transform3DGroup();
            t3d.Children.Add(_scale3D);
            t3d.Children.Add(new RotateTransform3D(_rotation));

            Viewport2DVisual3D card3D = new Viewport2DVisual3D
            {
                Geometry = SharedQuadMesh,
                Material = mat,
                Visual = cardVisualRoot,
                Transform = t3d
            };
            viewport.Children.Add(card3D);

            Content = viewport;
            ToolTip = "启动台 — 浏览并打开应用 (不占用卡片数量限制)";

            MouseEnter += OnCardMouseEnter;
            MouseLeave += OnCardMouseLeave;
            PreviewMouseLeftButtonUp += OnCardClick;
        }

        public void UpdateSize(double cardWidth, double cardHeight)
        {
            if (Math.Abs(Width - cardWidth) > 0.5) Width = cardWidth;
            if (Math.Abs(Height - cardHeight) > 0.5) Height = cardHeight;
        }

        public void ResetHoverState()
        {
            _rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            _rotation.Angle = _baseTiltAngle;
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleXProperty, null);
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleYProperty, null);
            _scale3D.ScaleX = 1.0;
            _scale3D.ScaleY = 1.0;
            _hoverGlow.BeginAnimation(OpacityProperty, null);
            _hoverGlow.Opacity = 0.0;
            _cardBorder.BorderBrush = CardBorderNormalBrush;
        }

        private void OnCardMouseEnter(object sender, MouseEventArgs e)
        {
            AnimateCard(Math.Max(2.0, _baseTiltAngle * 0.18), 1.07, 1.0);
            _cardBorder.BorderBrush = CardBorderHoverBrush;
        }

        private void OnCardMouseLeave(object sender, MouseEventArgs e)
        {
            AnimateCard(_baseTiltAngle, 1.0, 0.0);
            _cardBorder.BorderBrush = CardBorderNormalBrush;
        }

        private void OnCardClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Action h = LaunchpadRequested;
            if (h != null) h();
        }

        private void AnimateCard(double targetAngle, double targetScale, double glowOpacity)
        {
            Duration dur = TimeSpan.FromMilliseconds(210);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            _rotation.BeginAnimation(
                AxisAngleRotation3D.AngleProperty,
                new DoubleAnimation(targetAngle, dur) { EasingFunction = ease });

            _scale3D.BeginAnimation(
                ScaleTransform3D.ScaleXProperty,
                new DoubleAnimation(targetScale, dur) { EasingFunction = ease });

            _scale3D.BeginAnimation(
                ScaleTransform3D.ScaleYProperty,
                new DoubleAnimation(targetScale, dur) { EasingFunction = ease });

            _hoverGlow.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(glowOpacity, TimeSpan.FromMilliseconds(160)));
        }
    }
}
