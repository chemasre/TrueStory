using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace TrueStory
{
    public partial class FileEditor
    {
        public bool ShowLineNumbers
        {
            set
            {
                window.Settings.SetInt("ShowLineNumbers", value ? 1 : 0);
                lineNumbersEnabled = value;
                UpdateLineNumbers();
            }
        }

        public bool ShowCurrentLine
        {
            set
            {
                window.Settings.SetInt("ShowCurrentLine", value ? 1 : 0);
                currentLineEnabled = value;
                OverlayUpdate();
            }
        }

        public bool ShowMatchingBrackets
        {
            set
            {
                window.Settings.SetInt("ShowMatchingBrackets", value ? 1 : 0);
                matchingBracketsEnabled = value;
                OverlayUpdate();
            }
        }

        bool currentLineEnabled;
        Rectangle overlayCurrentLineRectangle;

        bool matchingBracketsEnabled;
        Rectangle overlayMatchingBracketEndRectangle;
        Rectangle overlayMatchingBracketStartRectangle;

        Point overlayColumnSelectStartPoint;
        Point overlayColumnSelectEndPoint;

        int overlaySelectAreaStartColumn;
        int overlaySelectAreaStartRow;
        int overlaySelectAreaEndColumn;
        int overlaySelectAreaEndRow;

        Rectangle overlaySelectAreaRectangle;

        class VirtualCursor
        {
            public int row;
            public int column;
            public Rectangle rectangle;
        }

        List<VirtualCursor> overlayVirtualCursors;

        StringBuilder overlayShiftBlockStringBuilder;
        StringBuilder overlayAreaSelectStringBuilder;

        const double overlayEpsilon = 0.1;

        void OverlayInit()
        {
            currentLineEnabled = (window.Settings.GetInt("ShowCurrentLine", 1) != 0);

            overlayCurrentLineRectangle = new();
            overlayCurrentLineRectangle.SetResourceReference(Rectangle.FillProperty, "TrueEditorCurrentLineBackground");
            //overlayCurrentLine.Fill = (Brush)App.Current.Resources["TrueEditorCurrentLineBackground"]; ;
            overlayCurrentLineRectangle.Stroke = null;
            overlayCurrentLineRectangle.IsHitTestVisible = false;
            overlayCurrentLineRectangle.Focusable = false;
            overlay.Children.Add(overlayCurrentLineRectangle);

            matchingBracketsEnabled = (window.Settings.GetInt("ShowMatchingBrackets", 1) != 0);

            overlayMatchingBracketStartRectangle = new();
            overlayMatchingBracketStartRectangle.SetResourceReference(Rectangle.FillProperty, "TrueEditorMatchingBracketsBackground");
            //overlayMatchingBracketStart.Fill = Brushes.Yellow;
            overlayMatchingBracketStartRectangle.Stroke = null;
            overlayMatchingBracketStartRectangle.IsHitTestVisible = false;
            overlayMatchingBracketStartRectangle.Focusable = false;
            overlay.Children.Add(overlayMatchingBracketStartRectangle);

            overlayMatchingBracketEndRectangle = new();
            overlayMatchingBracketEndRectangle.SetResourceReference(Rectangle.FillProperty, "TrueEditorMatchingBracketsBackground");
            //overlayMatchingBracketEnd.Fill = Brushes.Yellow;
            overlayMatchingBracketEndRectangle.Stroke = null;
            overlayMatchingBracketEndRectangle.IsHitTestVisible = false;
            overlayMatchingBracketEndRectangle.Focusable = false;
            overlay.Children.Add(overlayMatchingBracketEndRectangle);

            overlaySelectAreaRectangle = new();
            //overlayColumnSelect.SetResourceReference(Rectangle.FillProperty, "TrueStoryEditableText");

            Color c = ((SolidColorBrush)textBox.SelectionBrush).Color;
            c = Color.FromArgb((int)(Constants.editorSelectionDefaultOpacity * 255), c.R, c.G, c.B);

            overlaySelectAreaRectangle.Fill = new SolidColorBrush(c);
            overlaySelectAreaRectangle.IsHitTestVisible = false;
            overlaySelectAreaRectangle.Focusable = false;
            overlay.Children.Add(overlaySelectAreaRectangle);

            overlayVirtualCursors = new();

            overlayShiftBlockStringBuilder = new();

            overlayAreaSelectStringBuilder = new();

        }

        private void OverlayStartAreaSelect(Point p)
        {
            Size characterSize = OverlayCalculateColumnAndRowSize();
            Point origin = OverlayTextOrigin();

            p.X += textBox.HorizontalOffset;
            p.Y += textBox.VerticalOffset;
            overlaySelectAreaStartColumn = (int)((p.X - origin.X) / characterSize.Width);
            overlaySelectAreaStartRow = (int)((p.Y - origin.Y) / characterSize.Height);

            overlayColumnSelectStartPoint = new(origin.X + overlaySelectAreaStartColumn * characterSize.Width,
                                                origin.Y + overlaySelectAreaStartRow * characterSize.Height);

            overlayColumnSelectEndPoint = new(origin.X + (overlaySelectAreaStartColumn + 1) * characterSize.Width,
                                              origin.Y + (overlaySelectAreaStartRow + 1) * characterSize.Height);

            OverlayVirtualCursorsClear();
            OverlayVirtualCursorsAddAt(overlaySelectAreaStartColumn + 1, overlaySelectAreaStartRow);

        }

        private void OverlayUpdateAreaSelect(Point p)
        {
            Size characterSize = OverlayCalculateColumnAndRowSize();
            Point origin = OverlayTextOrigin();

            p.X += textBox.HorizontalOffset;
            p.Y += textBox.VerticalOffset;

            overlaySelectAreaEndColumn = (int)((p.X - origin.X) / characterSize.Width);
            overlaySelectAreaEndRow = (int)((p.Y - origin.Y) / characterSize.Height);

            if (overlaySelectAreaEndColumn < overlaySelectAreaStartColumn) { overlaySelectAreaEndColumn = overlaySelectAreaStartColumn; }
            if (overlaySelectAreaEndRow < overlaySelectAreaStartRow) { overlaySelectAreaEndRow = overlaySelectAreaStartRow; }

            overlayColumnSelectEndPoint = new(origin.X + (overlaySelectAreaEndColumn) * characterSize.Width,
                                              origin.Y + (overlaySelectAreaEndRow + 1) * characterSize.Height);

            overlayColumnSelectEndPoint.X = Math.Max(overlayColumnSelectEndPoint.X, overlayColumnSelectStartPoint.X);
            overlayColumnSelectEndPoint.Y = Math.Max(overlayColumnSelectEndPoint.Y, overlayColumnSelectStartPoint.Y);

            OverlayVirtualCursorsClear();

            int rowMin = Math.Min(overlaySelectAreaStartRow, overlaySelectAreaEndRow);
            int rowMax = Math.Max(overlaySelectAreaStartRow, overlaySelectAreaEndRow);
            int colMin = Math.Min(overlaySelectAreaStartColumn, overlaySelectAreaEndColumn);
            int colMax = Math.Max(overlaySelectAreaStartColumn, overlaySelectAreaEndColumn);
            for (int r = rowMin; r <= rowMax; r++)
            {
                OverlayVirtualCursorsAddAt(colMax, r);
            }

        }

        private bool OverlayProcessSelectedAreaEvent(KeyEventArgs e)
        {
            bool result = false;

            string? addedCharacter = null;

            if (e.Key != Key.Delete && e.Key != Key.Back && e.Key != Key.Return)
            {
                addedCharacter = UtilsKeyEventToString(e);
            }

            bool deleteCharacter = (overlaySelectAreaStartColumn == overlaySelectAreaEndColumn) &&
                                    (e.Key == Key.Delete || e.Key == Key.Back) && overlaySelectAreaStartColumn > 0;

            if (e.Key == Key.Escape || e.Key == Key.Return)
            {
                e.Handled = true;

                result = true;
            }
            else if (e.Key == Key.Delete || e.Key == Key.Back || addedCharacter != null)
            {
                if (overlaySelectAreaEndRow >= textBox.LineCount)
                {
                    overlayAreaSelectStringBuilder.Clear();
                    for (int i = 0; i < (overlaySelectAreaEndRow - textBox.LineCount + 1); i++)
                    { overlayAreaSelectStringBuilder.AppendLine(); }
                    textBox.AppendText(overlayAreaSelectStringBuilder.ToString());
                }

                int startCharIndex = textBox.GetCharacterIndexFromLineIndex(overlaySelectAreaStartRow);
                int endLineCharIndex = textBox.GetCharacterIndexFromLineIndex(overlaySelectAreaEndRow);
                string endLine = textBox.GetLineText(overlaySelectAreaEndRow);
                string endLineText = textBox.GetLineText(overlaySelectAreaEndRow);
                bool hasNewLine = endLineText.EndsWith(Environment.NewLine);
                int endLineLength = endLineText.Length - (hasNewLine ? Environment.NewLine.Length : 0);
                int endCharIndex = endLineCharIndex + endLineLength;

                textBox.Select(startCharIndex, endCharIndex - startCharIndex);

                string[] lines = textBox.SelectedText.Split(Environment.NewLine);

                overlayAreaSelectStringBuilder.Clear();

                for (int i = 0; i < lines.Length; i++)
                {
                    int startCol = overlaySelectAreaStartColumn;
                    int endCol = overlaySelectAreaEndColumn;
                    int colsToRemove = endCol - startCol;

                    if (startCol >= lines[i].Length)
                    {
                        overlayAreaSelectStringBuilder.Append(lines[i]);

                        if (addedCharacter != null || deleteCharacter)
                        {
                            for (int j = 0; j < startCol - lines[i].Length; j++) { overlayAreaSelectStringBuilder.Append(' '); }

                            if (addedCharacter != null) { overlayAreaSelectStringBuilder.Append(addedCharacter); }
                            else if (deleteCharacter && overlayAreaSelectStringBuilder.Length > 0) { overlayAreaSelectStringBuilder.Length -= 1; }
                        }
                    }
                    else
                    {
                        overlayAreaSelectStringBuilder.Append(lines[i], 0, startCol);

                        if (addedCharacter != null) { overlayAreaSelectStringBuilder.Append(addedCharacter); }
                        else if (deleteCharacter && overlayAreaSelectStringBuilder.Length > 0) { overlayAreaSelectStringBuilder.Length -= 1; }


                        if (startCol + colsToRemove < lines[i].Length)
                        {
                            overlayAreaSelectStringBuilder.Append(lines[i], startCol + colsToRemove, lines[i].Length - (startCol + colsToRemove));
                        }
                    }


                    if (i < lines.Length - 1) { overlayAreaSelectStringBuilder.Append(Environment.NewLine); }

                }

                textBox.SelectedText = overlayAreaSelectStringBuilder.ToString();

                overlaySelectAreaEndColumn = overlaySelectAreaStartColumn;
                overlayColumnSelectEndPoint.X = overlayColumnSelectStartPoint.X;

                if (addedCharacter != null || deleteCharacter)
                {
                    Size characterSize = OverlayCalculateColumnAndRowSize();
                    Point origin = OverlayTextOrigin();

                    if (addedCharacter != null)
                    {
                        overlaySelectAreaStartColumn++;
                        overlayColumnSelectStartPoint.X += characterSize.Width;
                        overlaySelectAreaEndColumn++;
                        overlayColumnSelectEndPoint.X += characterSize.Width;
                    }
                    else if (overlaySelectAreaStartColumn > 0)
                    {
                        overlaySelectAreaStartColumn--;
                        overlayColumnSelectStartPoint.X -= characterSize.Width;
                        overlaySelectAreaEndColumn--;
                        overlayColumnSelectEndPoint.X -= characterSize.Width;
                    }
                }

                OverlayVirtualCursorsClear();

                for (int r = overlaySelectAreaStartRow; r <= overlaySelectAreaEndRow; r++)
                {
                    OverlayVirtualCursorsAddAt(overlaySelectAreaEndColumn, r);
                }

                OverlayUpdate();

                e.Handled = true;
            }
            else if (e.Key != Key.LeftShift && e.Key != Key.RightShift)
            {
                textBox.CaretIndex = textBox.GetCharacterIndexFromLineIndex(overlaySelectAreaEndRow) + overlaySelectAreaEndColumn;
                textBox.SelectionLength = 0;

                result = true;
            }

            return result;
        }

        Rect? OverlayGetClipRect()
        {
            double clipTop;
            double clipBottom;
            double clipLeft;
            double clipRight;

            double scrollbarWidth;
            double scrollbarHeight;

            ScrollBar? verticalScrollBar = (ScrollBar?)Utils.FindChildRecursively(textBox,
                (c) => (c as ScrollBar)?.Orientation == Orientation.Vertical);

            ScrollBar? horizontalScrollBar = (ScrollBar?)Utils.FindChildRecursively(textBox,
                (c) => (c as ScrollBar)?.Orientation == Orientation.Horizontal);

            scrollbarWidth = (verticalScrollBar != null ? verticalScrollBar.ActualWidth : 0);
            scrollbarHeight = (horizontalScrollBar != null ? horizontalScrollBar.ActualHeight : 0);

            clipTop = titleLabel.ActualHeight;
            clipBottom = overlay.ActualHeight - infoBar.ActualHeight - scrollbarHeight;
            clipLeft = lineNumbersTextBox.ActualWidth;
            clipRight = overlay.ActualWidth - scrollbarWidth;

            if (clipLeft < clipRight && clipTop < clipBottom)
            { return new(clipLeft, clipTop, clipRight - clipLeft, clipBottom - clipTop); }
            else { return null; }
        }

        void OverlaySetVisibilityIfNeeded(Rectangle rectangle, Visibility visibility)
        {
            if (rectangle.Visibility != visibility) { rectangle.Visibility = visibility; }
        }

        void OverlayMatchRectIfNeeded(Rectangle rectangle, Rect rect)
        {
            if (Double.IsNaN(rectangle.Width) || Math.Abs(rectangle.Width - rect.Width) > overlayEpsilon) { rectangle.Width = rect.Width; }
            if (Double.IsNaN(rectangle.Height) || Math.Abs(rectangle.Height - rect.Height) > overlayEpsilon) { rectangle.Height = rect.Height; }

            Double left = Canvas.GetLeft(rectangle);
            Double top = Canvas.GetTop(rectangle);
            if (Double.IsNaN(left) || Math.Abs(left - rect.Left) > overlayEpsilon) { Canvas.SetLeft(rectangle, rect.Left); }
            if (Double.IsNaN(top) || Math.Abs(top - rect.Top) > overlayEpsilon) { Canvas.SetTop(rectangle, rect.Top); }

        }

        void OverlayUpdateRectangle(Rectangle rectangle, Rect rect, Rect clipRect)
        {
            double elementTop;
            double elementLeft;
            double elementWidth;
            double elementHeight;

            Point rectangleTopLeft = new(rect.Left, rect.Top);
            Point screenTopLeft = textBox.PointToScreen(rectangleTopLeft);
            Point canvasTopLeft = overlay.PointFromScreen(screenTopLeft);

            elementLeft = canvasTopLeft.X;
            elementWidth = rect.Width;

            elementTop = canvasTopLeft.Y;
            elementHeight = rect.Height;

            bool visible = Utils.Clip(clipRect.Left, clipRect.Top, clipRect.Right, clipRect.Bottom, ref elementLeft, ref elementTop, ref elementWidth, ref elementHeight);


            if (visible)
            {
                OverlayMatchRectIfNeeded(rectangle, new Rect(elementLeft, elementTop, elementWidth, elementHeight));
                OverlaySetVisibilityIfNeeded(rectangle, Visibility.Visible);
            }
            else
            {
                OverlaySetVisibilityIfNeeded(rectangle, Visibility.Collapsed);
            }

        }

        void OverlayUpdate()
        {
            bool showCurrentLine = currentLineEnabled && loaded && textBox.SelectionLength == 0 && editState == EditState.normal;
            if (showCurrentLine)
            {
                int currentLine = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                showCurrentLine = (currentLine >= textBox.GetFirstVisibleLineIndex() && currentLine <= textBox.GetLastVisibleLineIndex());
            }

            bool showMatchingBrackets = matchingBracketsEnabled && loaded && textBox.SelectionLength == 0 && editState == EditState.normal;
            if (showMatchingBrackets)
            {
                showMatchingBrackets = (textBox.Text.Length >= 2);
            }

            if (showMatchingBrackets)
            {
                int characterIndex = textBox.CaretIndex;
                int characterCount = textBox.Text.Length;
                if (characterIndex >= characterCount) { characterIndex = characterCount - 1; }
                char character = textBox.Text[characterIndex];
                showMatchingBrackets = Constants.matchingBracketsStartCharacters.Contains(character) ||
                                       Constants.matchingBracketsEndCharacters.Contains(character);

                if (!showMatchingBrackets && characterIndex > 0)
                {
                    characterIndex--;
                    character = textBox.Text[characterIndex];
                    showMatchingBrackets = Constants.matchingBracketsStartCharacters.Contains(character) ||
                                           Constants.matchingBracketsEndCharacters.Contains(character);
                }
            }

            if (showCurrentLine || showMatchingBrackets || editState == EditState.selectingArea || editState == EditState.areaSelected)
            {
                Rect? clipRect = OverlayGetClipRect();

                if (clipRect != null)
                {
                    if (showCurrentLine)
                    {
                        int currentLine = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                        int currentLineCharIndex = textBox.GetCharacterIndexFromLineIndex(currentLine);
                        Rect currentLineRect = textBox.GetRectFromCharacterIndex(currentLineCharIndex);

                        currentLineRect.X = 0;
                        currentLineRect.Width = clipRect.Value.Width;

                        OverlayUpdateRectangle(overlayCurrentLineRectangle, currentLineRect, clipRect.Value);
                    }

                    if (showMatchingBrackets)
                    {
                        int characterCount = textBox.Text.Length;
                        int characterIndex = textBox.CaretIndex;
                        if (characterIndex >= characterCount) { characterIndex = characterCount - 1; }
                        char character = textBox.Text[characterIndex];
                        if (!Constants.matchingBracketsStartCharacters.Contains(character) &&
                           !Constants.matchingBracketsEndCharacters.Contains(character))
                        {
                            characterIndex--;
                            character = textBox.Text[characterIndex];
                        }

                        bool isEnd = Constants.matchingBracketsEndCharacters.Contains(character);

                        int balance = -1;
                        int candidateIndex;

                        if (isEnd)
                        {
                            int endIndex = Array.FindIndex(Constants.matchingBracketsEndCharacters, (c) => c == character);
                            char startCharacter = Constants.matchingBracketsStartCharacters[endIndex];
                            char endCharacter = character;

                            candidateIndex = characterIndex - 1;
                            while (candidateIndex >= 0 && balance != 0)
                            {
                                char candidate = textBox.Text[candidateIndex];
                                if (candidate == endCharacter) { balance--; }
                                else if (candidate == startCharacter) { balance++; }

                                if (balance != 0) { candidateIndex--; }
                            }
                        }
                        else
                        {
                            int startIndex = Array.FindIndex(Constants.matchingBracketsStartCharacters, (c) => c == character);
                            char startCharacter = character;
                            char endCharacter = Constants.matchingBracketsEndCharacters[startIndex];

                            candidateIndex = characterIndex + 1;
                            while (candidateIndex < characterCount && balance != 0)
                            {
                                char candidate = textBox.Text[candidateIndex];
                                if (candidate == startCharacter) { balance--; }
                                else if (candidate == endCharacter) { balance++; }

                                if (balance != 0) { candidateIndex++; }
                            }
                        }

                        if (balance == 0)
                        {
                            Rect characterRect = textBox.GetRectFromCharacterIndex(characterIndex);
                            Rect characterRectTrail = textBox.GetRectFromCharacterIndex(characterIndex, true);
                            characterRect.Width = characterRectTrail.X - characterRect.X;

                            Rect candidateRect = textBox.GetRectFromCharacterIndex(candidateIndex);
                            Rect candidateRectTrail = textBox.GetRectFromCharacterIndex(candidateIndex, true);
                            candidateRect.Width = candidateRectTrail.X - candidateRect.X;

                            OverlayUpdateRectangle(overlayMatchingBracketStartRectangle, candidateRect, clipRect.Value);
                            OverlayUpdateRectangle(overlayMatchingBracketEndRectangle, characterRect, clipRect.Value);
                        }
                    }

                    if (editState == EditState.selectingArea || editState == EditState.areaSelected)
                    {
                        Rect rect = new(overlayColumnSelectStartPoint, overlayColumnSelectEndPoint);

                        rect.X -= textBox.HorizontalOffset;
                        rect.Y -= textBox.VerticalOffset;

                        if (rect.Width < 1) { rect.Width = 1; }

                        OverlayUpdateRectangle(overlaySelectAreaRectangle, rect, clipRect.Value);


                        Size characterSize = OverlayCalculateColumnAndRowSize();
                        Point origin = OverlayTextOrigin();

                        foreach (VirtualCursor c in overlayVirtualCursors)
                        {
                            Point p1 = new Point(origin.X + c.column * characterSize.Width, origin.Y + c.row * characterSize.Height);
                            Point p2 = new Point(origin.X + c.column * characterSize.Width, origin.Y + (c.row + 1) * characterSize.Height);
                            Rect cursorRect = new(p1, p2);

                            cursorRect.X -= textBox.HorizontalOffset;
                            cursorRect.Y -= textBox.VerticalOffset;

                            cursorRect.Width = 1;
                            cursorRect.Height -= 1;

                            OverlayUpdateRectangle(c.rectangle, cursorRect, clipRect.Value);

                        }

                    }
                }
            }



            if (!showCurrentLine)
            {
                OverlaySetVisibilityIfNeeded(overlayCurrentLineRectangle, Visibility.Collapsed);
            }

            if (!showMatchingBrackets)
            {
                OverlaySetVisibilityIfNeeded(overlayMatchingBracketStartRectangle, Visibility.Collapsed);
                OverlaySetVisibilityIfNeeded(overlayMatchingBracketEndRectangle, Visibility.Collapsed);
            }

            if (editState != EditState.selectingArea && editState != EditState.areaSelected)
            {
                OverlaySetVisibilityIfNeeded(overlaySelectAreaRectangle, Visibility.Collapsed);
            }

        }


        // Adapted from: https://stackoverflow.com/questions/9264398/how-to-calculate-wpf-textblock-width-for-its-known-font-size-and-characters

        private Size OverlayCalculateColumnAndRowSize()
        {
            Size result;

            string sampleText = "A";

            Double pixels = VisualTreeHelper.GetDpi(textBox).PixelsPerDip;
            NumberSubstitution substitution = new();
            Typeface face = new(textBox.FontFamily, textBox.FontStyle, textBox.FontWeight,
                                textBox.FontStretch);

            FormattedText formattedText = new(sampleText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                                face, textBox.FontSize, Brushes.Black, substitution, TextFormattingMode.Display, pixels);

            result = new(formattedText.WidthIncludingTrailingWhitespace, formattedText.Height);

            return result;
        }

        private Point OverlayTextOrigin()
        {
            Point result = new();

            textBox.ApplyTemplate();
            textBox.UpdateLayout();

            FrameworkElement content = (FrameworkElement)textBox.Template.FindName("PART_ContentHost", textBox);
            if (content != null)
            {
                Point pZero = new(0, 0);
                pZero = content.TranslatePoint(pZero, textBox);
                result.X = textBox.Padding.Left + textBox.BorderThickness.Left + pZero.X;
                result.Y = textBox.Padding.Top + textBox.BorderThickness.Top + pZero.Y;
            }
            else
            {
                result.X = textBox.Padding.Left + textBox.BorderThickness.Left + 2;
                result.Y = textBox.Padding.Top + textBox.BorderThickness.Top;
            }

            return result;
        }

        private void OverlayVirtualCursorsClear()
        {
            foreach (VirtualCursor c in overlayVirtualCursors)
            {
                overlay.Children.Remove(c.rectangle);
            }

            overlayVirtualCursors.Clear();
        }

        private void OverlayVirtualCursorsAddAt(int c, int r)
        {
            if (overlayVirtualCursors.Find((cursor) => cursor.column == c && cursor.row == r) == null)
            {
                Rectangle rectangle = new();
                rectangle.Fill = textBox.Foreground;
                overlayVirtualCursors.Add(
                    new() { column = c, row = r, rectangle = rectangle }
                );

                overlay.Children.Add(rectangle);
            }

        }

    }
}
