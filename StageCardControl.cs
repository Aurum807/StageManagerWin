using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace StageManagerWin
{
    public class StageCardControl : UserControl
    {
        private readonly StageGroup _group;
        private readonly double _baseTiltAngle;
        private readonly bool _isTopMode;
        private readonly AxisAngleRotation3D _rotation;
        private readonly ScaleTransform3D _scale3D;
        private readonly Border _hoverOverlay;
        private readonly Border _cardBorder;
        private readonly Button _mergeButton;
        private readonly TranslateTransform _cardSlide;
        private readonly ScaleTransform _cardPopScale;
        private readonly Image _thumbImage;
        private readonly UIElement _placeholderView;
        private readonly TextBlock _titleCaption;

        private static readonly Brush CardBgBrush;
        private static readonly Brush CardBorderNormalBrush;
        private static readonly Brush CardBorderHoverBrush;
        private static readonly Brush BackCardBgBrush;
        private static readonly Brush BackCardBorderBrush;
        private static readonly Brush SheenBrush;
        private static readonly Brush HoverOverlayBrush;
        private static readonly Brush IconBadgeBgBrush;
        private static readonly Brush MergeBtnBgBrush;
        private static readonly Brush CountPillBgBrush;
        private static readonly Brush ProcTextBrush;
        private static readonly DropShadowEffect CardShadowEffect;
        private static readonly DropShadowEffect BadgeShadowEffect;
        private static readonly ControlTemplate RoundButtonTemplate;
        private static readonly MeshGeometry3D SharedQuadMesh;

        static StageCardControl()
        {
            CardBgBrush = new LinearGradientBrush(
                Color.FromArgb(242, 30, 34, 44),
                Color.FromArgb(242, 18, 21, 28),
                90);
            CardBgBrush.Freeze();

            CardBorderNormalBrush = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255));
            CardBorderNormalBrush.Freeze();

            CardBorderHoverBrush = new SolidColorBrush(Color.FromArgb(235, 130, 195, 255));
            CardBorderHoverBrush.Freeze();

            BackCardBgBrush = new SolidColorBrush(Color.FromArgb(225, 42, 47, 60));
            BackCardBgBrush.Freeze();

            BackCardBorderBrush = new SolidColorBrush(Color.FromArgb(105, 255, 255, 255));
            BackCardBorderBrush.Freeze();

            SheenBrush = new LinearGradientBrush(
                Color.FromArgb(34, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255),
                90);
            SheenBrush.Freeze();

            HoverOverlayBrush = new LinearGradientBrush(
                Color.FromArgb(18, 0, 0, 0),
                Color.FromArgb(175, 8, 10, 16),
                90);
            HoverOverlayBrush.Freeze();

            IconBadgeBgBrush = new SolidColorBrush(Color.FromArgb(228, 26, 30, 40));
            IconBadgeBgBrush.Freeze();

            MergeBtnBgBrush = new SolidColorBrush(Color.FromArgb(210, 45, 136, 255));
            MergeBtnBgBrush.Freeze();

            CountPillBgBrush = new SolidColorBrush(Color.FromArgb(235, 56, 139, 253));
            CountPillBgBrush.Freeze();

            ProcTextBrush = new SolidColorBrush(Color.FromArgb(225, 235, 240, 250));
            ProcTextBrush.Freeze();

            CardShadowEffect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 8,
                Opacity = 0.52,
                RenderingBias = RenderingBias.Performance
            };
            CardShadowEffect.Freeze();

            BadgeShadowEffect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12,
                ShadowDepth = 3,
                Opacity = 0.55,
                RenderingBias = RenderingBias.Performance
            };
            BadgeShadowEffect.Freeze();

            RoundButtonTemplate = CreateRoundButtonTemplate();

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

        private Point _dragStartPoint;
        private bool _isMouseDown;
        private bool _dragTriggered;

        public event Action<StageGroup> ActivateRequested;
        public event Action<StageGroup> MergeRequested;
        public event Action<StageGroup> UngroupRequested;
        public event Action<StageGroup> CloseRequested;

        public StageGroup Group { get { return _group; } }

        public StageCardControl(StageGroup group, double cardWidth, double cardHeight, double tiltAngle, double cornerRadius, bool isTopMode)
        {
            _group = group;
            _baseTiltAngle = tiltAngle;
            _isTopMode = isTopMode;

            Width = cardWidth;
            Height = cardHeight;
            Margin = isTopMode ? new Thickness(5, 4, 5, 4) : new Thickness(6, 5, 6, 5);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;

            _cardSlide = new TranslateTransform(0, 0);
            _cardPopScale = new ScaleTransform(1.0, 1.0);
            TransformGroup rootTg = new TransformGroup();
            rootTg.Children.Add(_cardPopScale);
            rootTg.Children.Add(_cardSlide);
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = rootTg;

            // 2x Retina supersampled 2D visual host (560x352) for razor-sharp 3D perspective texture!
            double r = Math.Max(8.0, Math.Min(28.0, cornerRadius)) * 2.0;

            Grid cardVisualRoot = new Grid
            {
                Width = 560,
                Height = 352,
                Background = Brushes.Transparent
            };

            // Back stacked card indicator if this stage has multiple non-companion windows
            if (group.NonCompanionCount > 1)
            {
                ManagedWindow secondWin = null;
                int seen = 0;
                for (int i = 0; i < group.Windows.Count; i++)
                {
                    if (!group.Windows[i].IsFloatingCompanion)
                    {
                        seen++;
                        if (seen == 2) { secondWin = group.Windows[i]; break; }
                    }
                }

                Border backCard = new Border
                {
                    Width = 496,
                    Height = 296,
                    CornerRadius = new CornerRadius(r),
                    Background = BackCardBgBrush,
                    BorderBrush = BackCardBorderBrush,
                    BorderThickness = new Thickness(2.2),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 8, 12, 0),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(3.2)
                };

                if (secondWin != null && secondWin.Thumbnail != null)
                {
                    Image backImg = new Image
                    {
                        Source = secondWin.Thumbnail,
                        Stretch = Stretch.UniformToFill,
                        Opacity = 0.72,
                        Clip = new RectangleGeometry(new Rect(0, 0, 492, 292), r - 2, r - 2)
                    };
                    RenderOptions.SetBitmapScalingMode(backImg, BitmapScalingMode.HighQuality);
                    backCard.Child = backImg;
                }
                cardVisualRoot.Children.Add(backCard);
            }

            // Front primary card (512x312 @ 2x Retina)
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

            RectangleGeometry frontClip = new RectangleGeometry(new Rect(0, 0, 506, 306), Math.Max(8, r - 3), Math.Max(8, r - 3));
            frontClip.Freeze();
            Grid frontContent = new Grid
            {
                Width = 506,
                Height = 306,
                Clip = frontClip
            };

            ManagedWindow primary = group.PrimaryWindow;

            // Always create _thumbImage so live background frames can swap in seamlessly with zero rebuild!
            _thumbImage = new Image
            {
                Source = primary != null ? primary.Thumbnail : null,
                Stretch = Stretch.UniformToFill,
                Visibility = (primary != null && primary.Thumbnail != null) ? Visibility.Visible : Visibility.Collapsed,
                CacheMode = new BitmapCache()
            };
            RenderOptions.SetBitmapScalingMode(_thumbImage, BitmapScalingMode.HighQuality);
            frontContent.Children.Add(_thumbImage);

            // Frosted placeholder shown only while Thumbnail is null
            StackPanel placeholder = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = (primary != null && primary.Thumbnail != null) ? Visibility.Collapsed : Visibility.Visible
            };
            if (primary != null && primary.Icon != null)
            {
                Image bigIcon = new Image
                {
                    Source = primary.Icon,
                    Width = 96,
                    Height = 96,
                    Margin = new Thickness(0, 0, 0, 16)
                };
                RenderOptions.SetBitmapScalingMode(bigIcon, BitmapScalingMode.HighQuality);
                placeholder.Children.Add(bigIcon);
            }
            TextBlock procText = new TextBlock
            {
                Text = primary != null ? primary.ProcessName : "Window",
                Foreground = ProcTextBrush,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 28,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            placeholder.Children.Add(procText);
            _placeholderView = placeholder;
            frontContent.Children.Add(placeholder);

            // Subtle glass sheen
            Border sheen = new Border
            {
                IsHitTestVisible = false,
                Background = SheenBrush
            };
            frontContent.Children.Add(sheen);

            // Hover overlay (2x scaled typography & button)
            _hoverOverlay = new Border
            {
                Background = HoverOverlayBrush,
                Opacity = 0.0
            };

            Grid overlayGrid = new Grid();

            _mergeButton = new Button
            {
                Content = "+",
                Width = 52,
                Height = 52,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 18, 18, 0),
                FontSize = 30,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = MergeBtnBgBrush,
                BorderBrush = CardBorderNormalBrush,
                BorderThickness = new Thickness(2),
                ToolTip = isTopMode ? "添加到当前台前工作组 (或向下拖入中央)" : "添加到当前台前工作组 (或向右拖入中央)",
                Cursor = Cursors.Hand
            };
            _mergeButton.Template = RoundButtonTemplate;
            _mergeButton.Click += delegate(object s, RoutedEventArgs e)
            {
                e.Handled = true;
                RaiseMerge();
            };
            overlayGrid.Children.Add(_mergeButton);

            _titleCaption = new TextBlock
            {
                Text = group.DisplayTitle,
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                FontSize = 24,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(96, 0, 24, 20)
            };
            overlayGrid.Children.Add(_titleCaption);

            _hoverOverlay.Child = overlayGrid;
            frontContent.Children.Add(_hoverOverlay);

            // Floating macOS App Icon Badge at bottom-left (2x Retina)
            Border iconBadge = new Border
            {
                Width = 68,
                Height = 68,
                CornerRadius = new CornerRadius(20),
                Background = IconBadgeBgBrush,
                BorderBrush = CardBorderNormalBrush,
                BorderThickness = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(18, 0, 0, 18),
                IsHitTestVisible = false,
                Effect = BadgeShadowEffect
            };
            if (primary != null && primary.Icon != null)
            {
                Image badgeImg = new Image
                {
                    Source = primary.Icon,
                    Width = 44,
                    Height = 44,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(badgeImg, BitmapScalingMode.HighQuality);
                iconBadge.Child = badgeImg;
            }
            frontContent.Children.Add(iconBadge);

            if (group.NonCompanionCount > 1)
            {
                Border countPill = new Border
                {
                    CornerRadius = new CornerRadius(16),
                    Background = CountPillBgBrush,
                    Padding = new Thickness(12, 2, 12, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(66, 0, 0, 66),
                    IsHitTestVisible = false
                };
                countPill.Child = new TextBlock
                {
                    Text = group.NonCompanionCount.ToString(),
                    Foreground = Brushes.White,
                    FontSize = 20,
                    FontWeight = FontWeights.Bold
                };
                frontContent.Children.Add(countPill);
            }

            _cardBorder.Child = frontContent;
            cardVisualRoot.Children.Add(_cardBorder);

            Viewport3D viewport = new Viewport3D
            {
                IsHitTestVisible = true
            };

            PerspectiveCamera camera = new PerspectiveCamera
            {
                Position = new Point3D(0, 0, 3.05),
                LookDirection = new Vector3D(0, 0, -1),
                UpDirection = new Vector3D(0, 1, 0),
                FieldOfView = 35
            };
            viewport.Camera = camera;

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
            ToolTip = group.DisplayTitle;
            ContextMenu = BuildContextMenu();

            MouseEnter += OnCardMouseEnter;
            MouseLeave += OnCardMouseLeave;
            PreviewMouseLeftButtonDown += OnCardMouseDown;
            PreviewMouseMove += OnCardMouseMove;
            PreviewMouseLeftButtonUp += OnCardMouseUp;
        }

        /// <summary>
        /// Swaps the live thumbnail frame in-place with zero flicker and zero 3D viewport rebuild.
        /// </summary>
        public void UpdateThumbnail(BitmapSource newThumb)
        {
            if (newThumb == null) return;
            if (!object.ReferenceEquals(_thumbImage.Source, newThumb))
            {
                _thumbImage.Source = newThumb;
            }
            if (_thumbImage.Visibility != Visibility.Visible)
            {
                _thumbImage.Visibility = Visibility.Visible;
                _placeholderView.Visibility = Visibility.Collapsed;
            }
        }

        public void RefreshContent(double cardWidth, double cardHeight)
        {
            if (Math.Abs(Width - cardWidth) > 0.5) Width = cardWidth;
            if (Math.Abs(Height - cardHeight) > 0.5) Height = cardHeight;

            ManagedWindow primary = _group.PrimaryWindow;
            if (primary != null && primary.Thumbnail != null)
            {
                UpdateThumbnail(primary.Thumbnail);
            }

            string title = _group.DisplayTitle;
            if (_titleCaption.Text != title)
            {
                _titleCaption.Text = title;
                ToolTip = title;
            }
        }

        public void ResetHoverState()
        {
            _isMouseDown = false;
            _dragTriggered = false;
            _rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            _rotation.Angle = _baseTiltAngle;
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleXProperty, null);
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleYProperty, null);
            _scale3D.ScaleX = 1.0;
            _scale3D.ScaleY = 1.0;
            _hoverOverlay.BeginAnimation(OpacityProperty, null);
            _hoverOverlay.Opacity = 0.0;
            _cardBorder.BorderBrush = CardBorderNormalBrush;
        }

        public void PlayEntranceAnimation(bool isNewest, int staggerIndex)
        {
            Duration dur = TimeSpan.FromMilliseconds(isNewest ? 280 : 240);
            TimeSpan delay = TimeSpan.FromMilliseconds(Math.Max(0, staggerIndex) * 32);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            if (isNewest)
            {
                Opacity = 0.0;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(240)) { BeginTime = delay });

                if (_isTopMode)
                {
                    _cardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-28.0, 0.0, dur) { EasingFunction = ease, BeginTime = delay });
                }
                else
                {
                    _cardSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-34.0, 0.0, dur) { EasingFunction = ease, BeginTime = delay });
                }

                _cardPopScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease, BeginTime = delay });
                _cardPopScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease, BeginTime = delay });
            }
            else
            {
                if (_isTopMode)
                {
                    _cardSlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-18.0, 0.0, dur) { EasingFunction = ease, BeginTime = delay });
                }
                else
                {
                    _cardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-18.0, 0.0, dur) { EasingFunction = ease, BeginTime = delay });
                }
            }
        }

        public void PlayEntranceAnimation(bool isNewest)
        {
            PlayEntranceAnimation(isNewest, 0);
        }

        private ContextMenu BuildContextMenu()
        {
            ContextMenu menu = new ContextMenu();

            MenuItem switchItem = new MenuItem { Header = "切换到此应用" };
            switchItem.Click += delegate { RaiseActivate(); };
            menu.Items.Add(switchItem);

            MenuItem mergeItem = new MenuItem { Header = "添加到当前台前工作组" };
            mergeItem.Click += delegate { RaiseMerge(); };
            menu.Items.Add(mergeItem);

            if (_group.NonCompanionCount > 1)
            {
                MenuItem ungroupItem = new MenuItem { Header = "拆分此工作组" };
                ungroupItem.Click += delegate
                {
                    Action<StageGroup> h = UngroupRequested;
                    if (h != null) h(_group);
                };
                menu.Items.Add(ungroupItem);
            }

            menu.Items.Add(new Separator());

            MenuItem closeItem = new MenuItem { Header = "关闭窗口" };
            closeItem.Click += delegate
            {
                Action<StageGroup> h = CloseRequested;
                if (h != null) h(_group);
            };
            menu.Items.Add(closeItem);

            return menu;
        }

        private void OnCardMouseEnter(object sender, MouseEventArgs e)
        {
            AnimateCard(Math.Max(2.0, _baseTiltAngle * 0.18), 1.07, 1.0);
            _cardBorder.BorderBrush = CardBorderHoverBrush;
        }

        private void OnCardMouseLeave(object sender, MouseEventArgs e)
        {
            _isMouseDown = false;
            AnimateCard(_baseTiltAngle, 1.0, 0.0);
            _cardBorder.BorderBrush = CardBorderNormalBrush;
        }

        private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsClickOnMergeButton(e.OriginalSource as DependencyObject))
                return;

            _isMouseDown = true;
            _dragTriggered = false;
            _dragStartPoint = e.GetPosition(this);
        }

        private void OnCardMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isMouseDown || _dragTriggered || e.LeftButton != MouseButtonState.Pressed)
                return;

            Point current = e.GetPosition(this);
            bool pulledToStage = _isTopMode
                ? (current.Y - _dragStartPoint.Y > 44)
                : (current.X - _dragStartPoint.X > 50);

            if (pulledToStage)
            {
                _dragTriggered = true;
                _isMouseDown = false;
                RaiseMerge();
            }
        }

        private void OnCardMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isMouseDown) return;
            _isMouseDown = false;

            if (_dragTriggered) return;

            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                RaiseMerge();
            }
            else
            {
                RaiseActivate();
            }
        }

        private bool IsClickOnMergeButton(DependencyObject source)
        {
            DependencyObject cur = source;
            while (cur != null)
            {
                if (cur == _mergeButton) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void AnimateCard(double targetAngle, double targetScale, double overlayOpacity)
        {
            Duration dur = TimeSpan.FromMilliseconds(180);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation aRot = new DoubleAnimation(targetAngle, dur) { EasingFunction = ease };
            DoubleAnimation aSx = new DoubleAnimation(targetScale, dur) { EasingFunction = ease };
            DoubleAnimation aSy = new DoubleAnimation(targetScale, dur) { EasingFunction = ease };
            DoubleAnimation aOp = new DoubleAnimation(overlayOpacity, TimeSpan.FromMilliseconds(140));
            Timeline.SetDesiredFrameRate(aRot, 120);
            Timeline.SetDesiredFrameRate(aSx, 120);
            Timeline.SetDesiredFrameRate(aSy, 120);
            Timeline.SetDesiredFrameRate(aOp, 120);

            _rotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, aRot);
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleXProperty, aSx);
            _scale3D.BeginAnimation(ScaleTransform3D.ScaleYProperty, aSy);
            _hoverOverlay.BeginAnimation(OpacityProperty, aOp);
        }

        private void RaiseActivate()
        {
            Action<StageGroup> h = ActivateRequested;
            if (h != null) h(_group);
        }

        private void RaiseMerge()
        {
            Action<StageGroup> h = MergeRequested;
            if (h != null) h(_group);
        }

        private static ControlTemplate CreateRoundButtonTemplate()
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(26));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.MarginProperty, new Thickness(0, -4, 0, 0));
            border.AppendChild(cp);

            tpl.VisualTree = border;
            return tpl;
        }
    }
}
