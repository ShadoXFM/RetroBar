using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using RetroBar.Utilities;

namespace RetroBar.Controls
{
    /// <summary>
    /// The motion of a preview whose windows come and go, put in a window of its own (see PreviewOverlay): the pieces of the preview are drawn
    /// to pictures, the preview itself is put right in one step and hidden, and what the screen shows meanwhile is the overlay, which is given
    /// a picture at every refresh. When it is over, the preview (already as it is to be) is shown again and the overlay taken away.
    /// </summary>
    public partial class TaskButton
    {
        private long _previewOpenedAt;

        // How long the overlay and the preview are on the screen together at the start (until the preview is hidden) and at the end (until the overlay
        // goes): both seen together everything translucent in them is darker, so it is a frame or so. A variable of the environment can set another
        // value, in milliseconds, for trying.
        private static double OverlapMs(string name, double fallback) =>
            double.TryParse(Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) && value >= 0 ? value : fallback;
        private Action _overlayFinish;

        // Ends the motion that is going (if one is), with the preview as it is to be.
        private void FinishOverlay()
        {
            Action finish = _overlayFinish;
            _overlayFinish = null;
            finish?.Invoke();
        }

        /// <summary>
        /// Plays the change of the list of windows as an overlay. False if it cannot be done (the preview is not at rest, or it is on a bar at the
        /// side, or the pictures could not be made), with nothing changed: the caller does it the old way. decide (for a window that was only
        /// asked to close) is asked every few milliseconds, up to a little while after: true, it is going; false, it is not (a prompt came up, to save
        /// something); null, not known yet, and when the time is up it is taken to be going. The picture of the preview is up under the overlay meanwhile
        /// and nothing has moved, so a window that stays leaves nothing to see.
        /// </summary>
        private bool TryOverlay(Action change, ApplicationWindow entering, ApplicationWindow leaving, Func<bool?> decide = null, Action requestClose = null)
        {
            if (InWindowMotion)
            {
                return false;
            }

            var sinceStart = System.Diagnostics.Stopwatch.StartNew();
            FlushPreviewStills();
            FinishPreviewMotion();

            if (PreviewVertical || AppButton.ToolTip is not ToolTip { IsOpen: true } tip || _previewFadingOut || tip.Opacity < 0.99 ||
                Environment.TickCount64 - _previewOpenedAt < 450 || PresentationSource.FromVisual(tip) is not HwndSource source ||
                !GetWindowRect(source.Handle, out RECT window))
            {
                return false;
            }

            Grid root = Descendants<Grid>(tip).FirstOrDefault(g => g.Name == "PreviewRoot");
            ContentControl frame = root == null ? null : Descendants<ContentControl>(root).FirstOrDefault(c => c.Tag as string == "PreviewPopup");
            ItemsControl items = frame == null ? null : Descendants<ItemsControl>(frame).FirstOrDefault(c => c.Name == "PreviewItems");
            if (items == null || root.ActualWidth <= 0 || frame.ActualWidth <= 0 || root.Opacity < 1)
            {
                return false;
            }

            double scale = VisualTreeHelper.GetDpi(root).PixelsPerDip;

            List<TaskThumbnail> thumbnails = Descendants<TaskThumbnail>(tip).ToList();
            ContentPresenter firstContainer = GetPreviewItems(tip).Select(i => ContainerOf(i.Root)).FirstOrDefault(c => c != null && c.ActualWidth > 0);
            if (firstContainer == null)
            {
                return false;
            }

            // The overlay's window is made on its own thread while the pictures for it are drawn here: it is the size of the picture of the frame
            // (the preview's window) and the room a block needs either side.
            int chromeWidth = Math.Max(1, (int)Math.Round(root.ActualWidth * scale));
            int chromeHeight = Math.Max(1, (int)Math.Round(root.ActualHeight * scale));
            int margin = (int)Math.Round((firstContainer.ActualWidth + 8 + 16) * scale);
            int overlayWidth = chromeWidth + 2 * margin;
            int overlayLeft = window.Left + (window.Right - window.Left - overlayWidth) / 2;
            Action<bool> onReady = null;
            Action onDone = null;
            var overlay = new PreviewOverlay(overlayLeft, window.Top, overlayWidth, chromeHeight, ok => onReady(ok), () => onDone());
            overlay.TrackWindow = source.Handle;
            overlay.Start();

            // (With live pictures there are no copies: the overlay has the system's pictures of its own, which it moves with the blocks.)
            List<TaskThumbnail> stills = LivePreviewPictures ? new List<TaskThumbnail>() : thumbnails.Where(t => t.Freeze()).ToList();
            if (!LivePreviewPictures && stills.Count == 0)
            {
                overlay.Dismiss();
                return false;
            }

            long tFrozen = sinceStart.ElapsedMilliseconds, tBlocks = 0, tChrome = 0;
            OverlaySprite chrome;
            var blocks = new List<(ApplicationWindow Window, ContentPresenter Container, PreviewOverlay.Layer Layer)>();
            double frameBefore = frame.ActualWidth, rootBefore = root.ActualWidth;
            double frameLeft;
            System.Windows.Media.Effects.Effect rowEffect = items.Effect;
            try
            {
                // (The soft dark glow round the blocks is an effect on the row: in the pictures it would be a second one over the preview's own, and
                // everything round the blocks was darker for the moments the two were seen together.)
                items.Effect = null;
                root.UpdateLayout();
                frameLeft = frame.TranslatePoint(new Point(), root).X;
                foreach (PreviewItem item in GetPreviewItems(tip))
                {
                    ContentPresenter container = ContainerOf(item.Root);
                    if (container == null || container.ActualWidth <= 0)
                    {
                        continue;
                    }

                    Point inFrame = container.TranslatePoint(new Point(), frame);
                    Point inRoot = container.TranslatePoint(new Point(), root);
                    var layer = new PreviewOverlay.Layer
                    {
                        Sprite = OverlaySprite.RenderRegion(items, new Rect(container.TranslatePoint(new Point(), items), new Size(container.ActualWidth, container.ActualHeight)), scale),
                        X0 = (inFrame.X + frameLeft) * scale,
                        Y = (int)Math.Round(inRoot.Y * scale),
                    };
                    layer.X1 = layer.X0;
                    if (LivePreviewPictures && source.RootVisual is Visual rootVisual)
                    {
                        // Where each live picture is in the block, in pixels (the same rectangle the preview gives the system, less the block's own place).
                        Point blockInWindow = container.TransformToAncestor(rootVisual).Transform(new Point());
                        int blockLeft = (int)Math.Round(blockInWindow.X * scale), blockTop = (int)Math.Round(blockInWindow.Y * scale);
                        foreach (TaskThumbnail thumbnail in Descendants<TaskThumbnail>(container))
                        {
                            ManagedShell.Interop.NativeMethods.Rect place = thumbnail.Rect;
                            if (thumbnail.SourceWindowHandle != IntPtr.Zero && place.Right > place.Left && place.Bottom > place.Top)
                            {
                                layer.Thumbs.Add(new PreviewOverlay.Thumb
                                {
                                    Source = thumbnail.SourceWindowHandle,
                                    DX = place.Left - blockLeft,
                                    DY = place.Top - blockTop,
                                    Width = place.Right - place.Left,
                                    Height = place.Bottom - place.Top,
                                });
                            }
                        }
                    }

                    blocks.Add((item.Window, container, layer));
                }

                tBlocks = sinceStart.ElapsedMilliseconds;

                // The frame and its shadow, without the blocks.
                items.Visibility = Visibility.Hidden;
                root.UpdateLayout();
                chrome = OverlaySprite.Render(root, scale);
                items.Visibility = Visibility.Visible;
                items.Effect = rowEffect;
                root.UpdateLayout();
                tChrome = sinceStart.ElapsedMilliseconds;
            }
            catch (Exception)
            {
                items.Effect = rowEffect;
                overlay.Dismiss();
                items.Visibility = Visibility.Visible;
                foreach (TaskThumbnail thumbnail in stills)
                {
                    thumbnail.Thaw();
                }

                return false;
            }

            if (chrome.Width != chromeWidth || chrome.Height != chromeHeight)
            {
                overlay.Dismiss();
                foreach (TaskThumbnail thumbnail in stills)
                {
                    thumbnail.Thaw();
                }

                return false;
            }

            int roomPixels = (int)Math.Round(frameLeft * scale);
            int capPixels = (int)Math.Round((frameLeft + 14) * scale);

            HorizontalAlignment alignment = frame.HorizontalAlignment;
            PopupShadow shadow = Descendants<PopupShadow>(root).FirstOrDefault();
            ContentPresenter coming = null;
            bool changed = false;
            bool finished = false;
            int expectedWidth = 0;
            Dispatcher dispatcher = Dispatcher;

            // The window that was asked to close is asked when the overlay is up (see where the close button is pressed), and in any case once.
            bool closeSent = false;
            void SendClose()
            {
                if (!closeSent)
                {
                    closeSent = true;
                    requestClose?.Invoke();
                }
            }

            // The preview is made as it is to be: the change is made, the frame is laid out at its old width (the window as wide as the wider of the two)
            // and the blocks are measured where they will be.
            void ApplyChange()
            {
                changed = true;
                root.MinWidth = rootBefore;
                frame.HorizontalAlignment = HorizontalAlignment.Center;
                change();
                root.UpdateLayout();
            }

            void Finish(bool immediately)
            {
                if (finished)
                {
                    return;
                }

                finished = true;
                SendClose();
                PreviewOverlay.Note("finish immediately=" + immediately);
                if (ReferenceEquals(_overlayFinish, null) == false)
                {
                    _overlayFinish = null;
                }

                if (!changed)
                {
                    ApplyChange();
                }

                foreach (PreviewItem item in GetPreviewItems(tip))
                {
                    ContentPresenter container = ContainerOf(item.Root);
                    if (container != null && container != coming)
                    {
                        container.RenderTransform = null;
                        container.Opacity = 1;
                        container.IsHitTestVisible = true;
                    }
                }

                frame.ClearValue(FrameworkElement.WidthProperty);
                frame.HorizontalAlignment = alignment;
                root.ClearValue(FrameworkElement.MinWidthProperty);
                root.UpdateLayout();
                shadow?.ReleaseBlur();
                if (immediately)
                {
                    root.Opacity = 1;
                    shadow?.KeepBlur(false);
                }

                FitPreviewCloseButtons();

                void Comes()
                {
                    if (coming != null && AppButton.ToolTip is ToolTip { IsOpen: true } && !_previewFadingOut)
                    {
                        RunPreviewMotion(PreviewItemFade, null, progress => coming.Opacity = progress, () =>
                        {
                            coming.Opacity = 1;
                            coming.IsHitTestVisible = true;
                        });
                    }
                    else if (coming != null)
                    {
                        coming.Opacity = 1;
                        coming.IsHitTestVisible = true;
                    }
                }

                // The preview, as it is to be, is shown under the overlay (which stays over it, so there is never a frame with neither), and the
                // system's pictures are put back; when it has been on the screen for a few frames the overlay goes, over a few more.
                void Handover()
                {
                    PreviewOverlay.Note("handover");

                    // The glass is the preview's own from here on and the overlay's goes, in the one moment: with both on for a few frames the
                    // backdrop was tinted twice, a bright flash.
                    overlay?.BlurOff();
                    overlay?.ShowReal();
                    ResumeThumbs();
                    root.Opacity = 1;
                    // (The still of each picture goes when the overlay does: the system's picture is drawn over it, and with the two on the screen
                    // together what is translucent in the picture is seen twice, a lighter picture for the moments the still stays.)
                    double clearMs = OverlapMs("RETROBAR_OVERLAY_CLEAR_MS", 16);
                    ThawPreviewPictures(Math.Max(4, clearMs / 2));
                    // The overlay goes only when the preview's window has been drawn a few times since it was shown (it was hidden for the whole of the
                    // motion, and what it shows when it comes back is what it was drawn with a frame or two ago, if it has been drawn at all): a timer
                    // alone took it away a frame too early now and then, and the window was seen for a frame as it had been, to the right.
                    bool cleared = false;
                    int rendered = 0;
                    var shown = System.Diagnostics.Stopwatch.StartNew();
                    EventHandler onRender = null;
                    void ClearOverlay()
                    {
                        if (cleared)
                        {
                            return;
                        }

                        cleared = true;
                        System.Windows.Media.CompositionTarget.Rendering -= onRender;
                        PreviewOverlay.Note("clear");

                        // (Taken out at once, not faded: both seen together everything translucent in them is twice as dark.)
                        overlay?.Clear();
                        var gone = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(60) };
                        gone.Tick += (s3, e3) =>
                        {
                            gone.Stop();
                            PreviewOverlay.Note("dismiss");
                            shadow?.KeepBlur(false);
                            overlay?.Dismiss();
                            Comes();
                        };
                        gone.Start();
                    }

                    onRender = (s2, e2) =>
                    {
                        rendered++;
                        if (rendered >= 4 && shown.ElapsedMilliseconds >= clearMs)
                        {
                            ClearOverlay();
                        }
                    };
                    System.Windows.Media.CompositionTarget.Rendering += onRender;
                    root.InvalidateVisual();
                    var onScreen = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(120) };
                    onScreen.Tick += (s2, e2) =>
                    {
                        onScreen.Stop();
                        ClearOverlay();
                    };
                    onScreen.Start();
                }

                if (immediately)
                {
                    overlay?.Dismiss();
                    ResumeThumbs();
                    ThawPreviewPictures();
                    Comes();
                    return;
                }

                // (The preview has its size and place, and is on the screen under the overlay, before that is taken away: the window of a popup is
                // put right a little after the layout is.)
                var waited = System.Diagnostics.Stopwatch.StartNew();
                var settle = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
                settle.Tick += (s, e) =>
                {
                    bool placed = expectedWidth <= 0 || (PresentationSource.FromVisual(tip) is HwndSource now && GetWindowRect(now.Handle, out RECT rect) &&
                        Math.Abs(rect.Right - rect.Left - expectedWidth) <= 2);
                    if (placed || waited.ElapsedMilliseconds >= 300)
                    {
                        PreviewOverlay.Note("placed=" + placed + " after " + waited.ElapsedMilliseconds);
                        settle.Stop();
                        Handover();
                    }
                };
                settle.Start();
            }

            // The overlay is on the screen, with the picture of the preview: the preview under it is hidden at once (the two one over the other, with the
            // glass of both, were darker than either), and its glass kept on.
            void ResumeThumbs()
            {
                foreach (TaskThumbnail thumbnail in thumbnails)
                {
                    thumbnail.ResumeLive();
                }
            }

            void HideReal()
            {
                foreach (TaskThumbnail still in stills)
                {
                    still.HideLive();
                }

                if (LivePreviewPictures)
                {
                    // (The overlay has pictures of its own, which are already on: the preview's go off, and are put back where the blocks are
                    // when it is over.)
                    foreach (TaskThumbnail thumbnail in thumbnails)
                    {
                        thumbnail.SuspendLive();
                    }
                }

                shadow?.KeepBlur(true);
                root.Opacity = 0.01;  // (Not 0: what is not shown at all is not drawn, and is a good while being drawn again - see Handover.)
            }

            // The preview is put right under the overlay, and the motion starts.
            void Proceed()
            {
                ApplyChange();
                double frameAfter = frame.ActualWidth, rootAfter = root.ActualWidth;
                double frameLeftAfter = frameLeft;  // (the room round the frame; where the frame is in the held window does not count)
                foreach (PreviewItem item in GetPreviewItems(tip))
                {
                    ContentPresenter container = ContainerOf(item.Root);
                    if (container == null)
                    {
                        continue;
                    }

                    int index = blocks.FindIndex(b => ReferenceEquals(b.Window, item.Window));
                    if (index >= 0)
                    {
                        blocks[index].Layer.X1 = (container.TranslatePoint(new Point(), frame).X + frameLeftAfter) * scale;
                    }

                    if (ReferenceEquals(item.Window, entering))
                    {
                        container.Opacity = 0;
                        container.IsHitTestVisible = false;
                        coming = container;
                    }
                }

                // The leaving block fades away where it was, first, and then the others glide.
                double glideStart = 0;
                if (leaving != null)
                {
                    PreviewOverlay.Layer gone = blocks.FirstOrDefault(b => ReferenceEquals(b.Window, leaving)).Layer;
                    if (gone != null)
                    {
                        gone.FadeFrom = 1;
                        gone.FadeTo = 0;
                        gone.FadeStart = 0;
                        gone.FadeEnd = 90;
                        glideStart = 0;
                    }
                }

                root.MinWidth = Math.Max(rootBefore, rootAfter);
                frame.Width = frameBefore;
                root.UpdateLayout();
                try
                {
                    if (PreviewOverlay.Logging)
                        System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrobar_overlay.log"),
                        "go frozen=" + tFrozen + " blocks=" + tBlocks + " chrome=" + tChrome + " ready=" + sinceStart.ElapsedMilliseconds + "ms frameBefore=" + frameBefore + " frameAfter=" + frameAfter + " rootBefore=" + rootBefore + " rootAfter=" + rootAfter + " frameLeft=" + frameLeft + "/" + frameLeftAfter + " scale=" + scale +
                        " chrome=" + chrome.Width + "x" + chrome.Height + " window=" + window.Left + "," + window.Top + "," + (window.Right - window.Left) + "x" + (window.Bottom - window.Top) +
                        " layers=" + string.Join(";", blocks.Select(b => b.Layer.X0.ToString("F0") + ">" + b.Layer.X1.ToString("F0") + "@" + b.Layer.Y + " " + b.Layer.Sprite.Width + "x" + b.Layer.Sprite.Height)) + Environment.NewLine);
                }
                catch
                {
                }

                expectedWidth = (int)Math.Round((frameAfter + 2 * frameLeftAfter) * scale);
                PreviewOverlay.Note("go");
                overlay.Go(expectedWidth, glideStart, 210);
            }

            // The window was asked to close and is still there: a prompt that came up (to save something) keeps it, and nothing is done.
            void Decide()
            {
                var asked = System.Diagnostics.Stopwatch.StartNew();
                var poll = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(8) };
                poll.Tick += (s5, e5) =>
                {
                    if (finished)
                    {
                        poll.Stop();
                        return;
                    }

                    bool? answer = null;
                    try
                    {
                        answer = decide();
                    }
                    catch (Exception)
                    {
                    }

                    if (answer == false)
                    {
                        poll.Stop();
                        finished = true;
                        _overlayFinish = null;
                        root.Opacity = 1;
                        shadow?.KeepBlur(false);
                        overlay.Dismiss();
                        ResumeThumbs();
                        ThawPreviewPictures();
                    }
                    else if (answer == true || sinceStart.ElapsedMilliseconds > 170)
                    {
                        poll.Stop();
                        Proceed();
                    }
                };
                poll.Start();
            }

            onReady = ok =>
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    SendClose();
                    if (finished)
                    {
                        return;
                    }

                    if (!ok)
                    {
                        Finish(true);
                        return;
                    }

                    // The overlay is up and clear: everything is put in it at once, and a frame after (it has to be on the screen before what is under
                    // it goes, or there is only the glass) the preview goes. Both seen together everything translucent in them - the frame, its shadow,
                    // the shadow of each picture - is twice as dark, so it is for as short a time as it can be.
                    overlay.HideOnPresent = source.Handle;
                    overlay.ShowChrome();
                    var hide = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(OverlapMs("RETROBAR_OVERLAY_HIDE_MS", 6)) };
                    hide.Tick += (s6, e6) =>
                    {
                        hide.Stop();
                        if (finished)
                        {
                            return;
                        }

                        HideReal();
                        if (decide == null)
                        {
                            Proceed();
                            return;
                        }

                        Decide();
                    };
                    hide.Start();
                }));
            onDone = () =>
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    if (!finished)
                    {
                        Finish(false);
                    }
                }));

            // A preview that has Windows' own blur (a window under it, see PopupBlur.UseNative): that window is moved with the frame, and no glass is
            // asked of the preview's window.
            if (shadow != null && PopupBlur.IsNative(shadow))
            {
                overlay.NativeGlass = PopupBlur.NativeHandle(shadow);
                overlay.NoGlass = true;
            }

            if (shadow != null && (PopupBlur.DirectAvailable || PopupBlur.IsNative(shadow)) && PopupBlur.FrameOf(shadow) is FrameworkElement drawn && drawn.ActualWidth > 0)
            {
                Point topLeft = drawn.TranslatePoint(new Point(), root);
                Point bottomRight = drawn.TranslatePoint(new Point(drawn.ActualWidth, drawn.ActualHeight), root);
                overlay.BlurInsets = new[]
                {
                    (int)Math.Round(topLeft.X * scale),
                    (int)Math.Round(topLeft.Y * scale),
                    chrome.Width - (int)Math.Round(bottomRight.X * scale),
                    chrome.Height - (int)Math.Round(bottomRight.Y * scale),
                };
            }

            _overlayFinish = () => Finish(true);
            overlay.Provide(chrome, capPixels, blocks.Select(b => b.Layer).ToList());
            return true;
        }
    }
}
