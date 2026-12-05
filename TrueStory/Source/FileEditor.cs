using System.Diagnostics;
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
    public class FileEditor
    {
        public event OnContentsChangedHandler? OnContentsChanged;

        public TextBox TextBox { get { return textBox; } }
        public bool IsFileLoaded { get { return loaded; } }
        public string LoadedFilePath { get { return loadedFilePath; } }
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
                UpdateOverlay();
            }
        }


        public struct ContentChange
        {
            public int Offset;
            public int Added;
            public string AddedText;
            public int Removed;
            public long DeltaTime;
        }

        public delegate void OnContentsChangedHandler(ContentChange c);

        MainWindow window;
        TextBox textBox;
        TextBox lineNumbersTextBox;

        Label titleLabel;
        Label infoBar;
        Canvas overlay;

        bool ignoreChanges;

        long lastChangeTime;

        bool loaded;
        string loadedFilePath;

        string? lastSearch;
        bool lastSearchIsCaseSensitive;

        bool lineNumbersEnabled;
        int lineNumbersPreviousCount;
        StringBuilder lineNumbersStringBuilder;

        bool currentLineEnabled;
        Rectangle overlayCurrentLine;

        public FileEditor(MainWindow _window)
        {
            DataObject.AddPastingHandler(_window.FileEditorTextBox, OnFileContentsPaste);
            DataObject.AddCopyingHandler(_window.FileEditorTextBox, OnFileContentsCopy);

            _window.FileEditorTextBox.ContextMenu = null;

            _window.FileEditorTextBox.TextChanged += OnTextBoxTextChanged;
            _window.FileEditorTextBox.PreviewKeyDown += OnKeyDown;
            _window.FileEditorTextBox.SelectionChanged += OnSelectionChanged;

            _window.LayoutUpdated += OnLayoutUpdated;

            textBox = _window.FileEditorTextBox;
            lineNumbersTextBox = _window.FileEditorLineNumbersTextBox;
            titleLabel = _window.FileEditorTitleLabel;
            infoBar = _window.FileEditorInfoBarLabel;
            overlay = _window.FileEditorOverlay;

            _window.UndoMenuAction.Click += OnMenuUndo;
            _window.RedoMenuAction.Click += OnMenuRedo;
            _window.CutMenuAction.Click += OnMenuCut;
            _window.CopyMenuAction.Click += OnMenuCopy;
            _window.PasteMenuAction.Click += OnMenuPaste;
            _window.FindMenuAction.Click += OnMenuFind;
            _window.RepeatFindMenuAction.Click += OnMenuRepeatFind;
            _window.GotoLineMenuAction.Click += OnMenuGotoLine;

            _window.FileEditorTextBox.FontSize = _window.TextSize;
            _window.FileEditorLineNumbersTextBox.FontSize = _window.TextSize;
            _window.OnTextSizeChanged += OnTextSizeChanged;

            window = _window;

            loaded = false;
            loadedFilePath = "";

            lastSearch = null;
            lastSearchIsCaseSensitive = false;
            
            lineNumbersEnabled = (window.Settings.GetInt("ShowLineNumbers", 1) != 0);
            UpdateLineNumbers();
            lineNumbersStringBuilder = new();
            lineNumbersPreviousCount = 0;

            currentLineEnabled = (window.Settings.GetInt("ShowCurrentLine", 1) != 0);
            overlayCurrentLine = new();
            overlayCurrentLine.SetResourceReference(Rectangle.FillProperty, "TrueEditorCurrentLineBackground");
            //overlayCurrentLine.Fill = (Brush)App.Current.Resources["TrueEditorCurrentLineBackground"]; ;
            overlayCurrentLine.Stroke = null;
            overlayCurrentLine.IsHitTestVisible = false;
            overlayCurrentLine.Focusable = false;
            overlay.Children.Add(overlayCurrentLine);
            UpdateOverlay();

            UpdateInfoBar();
            UpdateLineNumbers();

            UpdateEditMenu();
            UpdateToolsMenu();
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            UpdateOverlay();
        }

        private void OnMenuRedo(object sender, RoutedEventArgs e)
        {
            DoRedo();
        }

        private void OnMenuUndo(object sender, RoutedEventArgs e)
        {
            DoUndo();
        }

        private void OnTextSizeChanged(int size)
        {
            textBox.FontSize = size;
            lineNumbersTextBox.FontSize = size;
        }

        private void OnMenuFind(object sender, RoutedEventArgs e)
        {
            DoFind();
        }

        private void OnMenuRepeatFind(object sender, RoutedEventArgs e)
        {
            DoFind(true);
        }

        private void OnMenuGotoLine(object sender, RoutedEventArgs e)
        {
            DoGoto();
        }

        void OnMenuPaste(object sender, RoutedEventArgs e)
        {
            DoPaste();
        }

        void OnMenuCopy(object sender, RoutedEventArgs e)
        {
            DoCopyOrCut(false);
        }

        void OnMenuCut(object sender, RoutedEventArgs e)
        {
            DoCopyOrCut(true);
        }

        public void Load(string _filePath, string _text)
        {
            ignoreChanges = true;
            textBox.Text = _text;
            textBox.IsUndoEnabled = false;
            textBox.IsUndoEnabled = true;
            ignoreChanges = false;

            lastSearch = null;
            lastSearchIsCaseSensitive = false;

            lastChangeTime = DateTimeOffset.Now.ToUnixTimeMilliseconds();

            loadedFilePath = _filePath;
            loaded = true;

            UpdateInfoBar();
            UpdateLineNumbers(true);
            UpdateEditMenu();
            UpdateToolsMenu();
        }

        public void Unload()
        {
            ignoreChanges = true;
            textBox.Text = "";
            textBox.IsUndoEnabled = false;
            textBox.IsUndoEnabled = true;
            ignoreChanges = false;

            loaded = false;

            UpdateInfoBar();
            UpdateLineNumbers();
            UpdateEditMenu();
            UpdateToolsMenu();
        }


        void UpdateInfoBar()
        {
            if (loaded)
            {
                int line = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                int count = textBox.LineCount;
                int column = textBox.CaretIndex - textBox.GetCharacterIndexFromLineIndex(line);
                infoBar.Content = String.Format("Línea {0:0} Columna {1:0} Total líneas {2:0}", line + 1, column + 1, count);
            }
            else
            {
                infoBar.Content = "Barra de información";
            }
        }

        void UpdateLineNumbers(bool forceUpdate = false)
        {
            if (loaded && lineNumbersEnabled)
            {
                if (lineNumbersPreviousCount != textBox.LineCount || forceUpdate)
                {
                    lineNumbersStringBuilder.Clear();
                    for (int i = 0; i < textBox.LineCount; i++)
                    {
                        lineNumbersStringBuilder.AppendLine((i + 1).ToString());
                    }

                    lineNumbersTextBox.Text = lineNumbersStringBuilder.ToString();
                    lineNumbersTextBox.ScrollToVerticalOffset(textBox.VerticalOffset);

                    lineNumbersPreviousCount = textBox.LineCount;
                }


                lineNumbersTextBox.Visibility = Visibility.Visible;
                lineNumbersTextBox.BorderThickness = new(1, 1, 0, 1);
                textBox.BorderThickness = new(0, 1, 1, 1);
            }
            else
            {
                lineNumbersTextBox.Visibility = Visibility.Collapsed;
                textBox.BorderThickness = new(1, 1, 1, 1);
            }

        }

        void DoCopyOrCut(bool isCut)
        {
            SharedClipboard.Content = textBox.SelectedText;
            if (isCut)
            {
                if (textBox.SelectionLength > 0)
                {
                    ContentChange c = new();
                    c.Offset = textBox.SelectionStart;
                    c.Added = 0;
                    c.AddedText = "";
                    c.Removed = textBox.SelectionLength;
                    long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                    c.DeltaTime = time - lastChangeTime;
                    lastChangeTime = time;

                    Utils.Log("Change Offset:" + c.Offset + " Added: " + c.Added + " Removed: " + c.Removed + " Text: " + c.AddedText);

                    ignoreChanges = true;
                    textBox.SelectedText = "";
                    ignoreChanges = false;

                    OnContentsChanged?.Invoke(c);
                }
            }
        }

        void DoPaste()
        {
            if (SharedClipboard.Content != null)
            {
                if (textBox.SelectionLength > 0)
                {
                    ContentChange c = new();
                    c.Offset = textBox.SelectionStart;
                    c.Added = SharedClipboard.Content.Length;
                    c.AddedText = SharedClipboard.Content;
                    c.Removed = textBox.SelectionLength;
                    long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                    c.DeltaTime = time - lastChangeTime;
                    lastChangeTime = time;

                    Utils.Log("Change Offset:" + c.Offset + " Added: " + c.Added + " Removed: " + c.Removed + " Text: " + c.AddedText);

                    ignoreChanges = true;
                    textBox.SelectedText = SharedClipboard.Content;
                    ignoreChanges = false;

                    OnContentsChanged?.Invoke(c);
                }
                else
                {
                    ContentChange c = new();
                    c.Offset = textBox.CaretIndex;
                    c.Added = SharedClipboard.Content.Length;
                    c.AddedText = SharedClipboard.Content;
                    c.Removed = 0;
                    long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                    c.DeltaTime = time - lastChangeTime;
                    lastChangeTime = time;

                    ignoreChanges = true;
                    int p = textBox.CaretIndex;
                    textBox.Text = textBox.Text.Insert(textBox.CaretIndex, SharedClipboard.Content);
                    textBox.CaretIndex = p + SharedClipboard.Content.Length;
                    ignoreChanges = false;

                    OnContentsChanged?.Invoke(c);
                }
            }
        }

        void DoFind(bool isRepeat = false)
        {

            bool searchCancelled = false;
            bool isCaseSensitive = false;
            string? searchText = null;

            if (!isRepeat)
            {
                DialogFind d = new();

                d.Owner = window;

                d.Message.Text = "Texto a buscar";
                d.Input.Text = textBox.SelectionLength > 0 ? textBox.SelectedText : (lastSearch ?? "");

                bool? result = d.ShowDialog();

                if (result.GetValueOrDefault())
                {
                    searchText = d.Input.Text;
                    isCaseSensitive = d.CaseSensitiveCheckBox.IsChecked.GetValueOrDefault();
                }
                else
                {
                    searchCancelled = true;
                }
            }
            else
            {
                Debug.Assert(lastSearch != null);

                searchText = lastSearch;
                isCaseSensitive = lastSearchIsCaseSensitive;
            }

            if (!searchCancelled)
            {
                Debug.Assert(searchText != null);

                textBox.Focus();

                if (textBox.CaretIndex < 0 || textBox.CaretIndex >= textBox.Text.Length)
                {
                    textBox.CaretIndex = 0;
                }

                int searchStart;
                bool continueSearch;
                bool restarted = false;

                do
                {
                    searchStart = textBox.CaretIndex;

                    if (textBox.SelectedText == searchText) { searchStart += textBox.SelectionLength; }

                    continueSearch = false;

                    string text = textBox.Text.Substring(searchStart);

                    if (!isCaseSensitive)
                    {
                        text = text.ToLower();
                        searchText = searchText.ToLower();
                    }

                    int foundOffset = text.IndexOf(searchText);

                    if (foundOffset >= 0)
                    {
                        int line;
                        line = textBox.GetLineIndexFromCharacterIndex(searchStart + foundOffset);
                        textBox.ScrollToLine(line);

                        textBox.CaretIndex = searchStart + foundOffset;

                        textBox.SelectionStart = searchStart + foundOffset;
                        textBox.SelectionLength = searchText.Length;
                    }
                    else if (!restarted)
                    {
                        MessageBoxResult questionResult = MessageBox.Show("No se ha encontrado el texto ¿quieres buscar otra vez desde el principio?", "Texto no encontrado", MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (questionResult == MessageBoxResult.Yes)
                        {
                            textBox.CaretIndex = 0;
                            continueSearch = true;
                            restarted = true;
                        }
                    }
                    else
                    {
                        MessageBox.Show("El texto no aparece en el documento.", "Texto no encontrado", MessageBoxButton.OK, MessageBoxImage.Information);
                    }

                } while (continueSearch);

                lastSearch = searchText;
                lastSearchIsCaseSensitive = isCaseSensitive;
            }

            UpdateEditMenu();
        }

        private void DoRepeatFind()
        {
            DoFind(true);
        }


        void DoGoto()
        {
            DialogGotoLine d = new();

            d.Owner = window;

            d.Message.Text = String.Format("Ir a línea ({0:0} - {1:0})", 1, textBox.LineCount);
            d.MaxLines = textBox.LineCount;
            d.Input.Text = "1";

            bool? result = d.ShowDialog();

            if (result.GetValueOrDefault())
            {
                textBox.Focus();
                textBox.CaretIndex = textBox.GetCharacterIndexFromLineIndex(d.Line);
                textBox.ScrollToLine(d.Line);
            }

        }

        void DoUndo()
        {
            if(textBox.CanUndo)
            {
                textBox.Undo();
            }
        }

        void DoRedo()
        {
            if(textBox.CanRedo)
            {
                textBox.Redo();
            }
        }

        void OnFileContentsCopy(object sender, DataObjectCopyingEventArgs e)
        {
            bool isText = e.DataObject.GetDataPresent(DataFormats.UnicodeText, true);

            if (isText)
            {
                string text = (string)e.DataObject.GetData(DataFormats.UnicodeText);

                Utils.Log("Detected copy: " + text);

                DoCopyOrCut(Keyboard.IsKeyDown(Key.X));

                UpdateEditMenu();

            }
            else
            {
                Utils.Log("Unrecognized copy");
            }

            e.CancelCommand();
            Utils.Log("Copy cancelled");

        }

        void OnFileContentsPaste(object sender, DataObjectPastingEventArgs e)
        {
            bool isText = e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true);

            if (isText)
            {
                string text = (string)e.SourceDataObject.GetData(DataFormats.UnicodeText);
                e.FormatToApply = DataFormats.Text;

                Utils.Log("Detected paste: " + text);


                DoPaste();

            }
            else
            {
                Utils.Log("Unrecognized paste");
            }

            e.CancelCommand();
            Utils.Log("Paste cancelled");
        }

        void OnTextBoxTextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateEditMenu();


            if (!ignoreChanges)
            {
                //Utils.Log("----------------------------------------------------");

                foreach (TextChange c in e.Changes)
                {
                    // Utils.Log("Text changed at " + c.Offset + ": added length " + c.AddedLength + ", removed length " + c.RemovedLength);
                }

                Debug.Assert(e.Changes.Count == 1);

                if (e.Changes.Count == 1)
                {
                    TextChange c = e.Changes.First();
                    string text = "";
                    if (c.AddedLength > 0)
                    {
                        text = textBox.Text.Substring(c.Offset, c.AddedLength);
                    }

                    ContentChange cc = new();
                    cc.Offset = c.Offset;
                    cc.Added = c.AddedLength;
                    cc.AddedText = text;
                    cc.Removed = c.RemovedLength;

                    long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                    cc.DeltaTime = time - lastChangeTime;

                    lastChangeTime = time;

                    Utils.Log("Change Offset:" + cc.Offset + " Added: " + cc.Added + " Removed: " + cc.Removed + " Text: " + cc.AddedText);

                    OnContentsChanged?.Invoke(cc);
                }
            }

            UpdateLineNumbers();



        }

        void DoRemoveTabSpacesAt(int position)
        {
            ignoreChanges = true;

            string part1 = textBox.Text.Substring(0, position);
            string part2 = textBox.Text.Substring(position);

            int i = 0;
            int countSpaces = 0;
            bool nonSpaceFound = false;
            while(i < Constants.tabAsSpaces.Length && i < part2.Length && !nonSpaceFound)
            {
                if(part2[i] == ' ')
                {   countSpaces ++;
                    i ++;
                }
                else { nonSpaceFound = true; }
            }

            part2 = part2.Substring(countSpaces);

            textBox.Text = part1 + part2;

            ignoreChanges = false;

            if(countSpaces > 0)
            {
                ContentChange c = new();
                c.Offset = position;
                c.Added = 0;
                c.AddedText = "";
                c.Removed = countSpaces;
                long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                c.DeltaTime = time - lastChangeTime;

                lastChangeTime = time;

                Utils.Log("Change Offset:" + c.Offset + " Added: " + c.Added + " Removed: " + c.Removed + " Text: " + c.AddedText);

                OnContentsChanged?.Invoke(c);
            }

        }

        void DoAddTabSpacesAt(int position)
        {
            ignoreChanges = true;
            textBox.Text = textBox.Text.Insert(position, Constants.tabAsSpaces);
            textBox.CaretIndex = position + Constants.tabAsSpaces.Length;
            ignoreChanges = false;

            ContentChange c = new();
            c.Offset = position;
            c.Added = Constants.tabAsSpaces.Length;
            c.AddedText = Constants.tabAsSpaces;
            c.Removed = 0;
            long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            c.DeltaTime = time - lastChangeTime;

            lastChangeTime = time;

            Utils.Log("Change Offset:" + c.Offset + " Added: " + c.Added + " Removed: " + c.Removed + " Text: " + c.AddedText);

            OnContentsChanged?.Invoke(c);
        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Tab)
            {
                bool isRemove = (e.KeyboardDevice.IsKeyDown(Key.LeftShift) || e.KeyboardDevice.IsKeyDown(Key.RightShift));

                double previousScrollOffset = textBox.VerticalOffset;

                if(textBox.SelectionLength > 0)
                {
                    int startLine = textBox.GetLineIndexFromCharacterIndex(textBox.SelectionStart);
                    int endLine = textBox.GetLineIndexFromCharacterIndex(textBox.SelectionStart + textBox.SelectionLength);

                    for(int line = startLine; line <= endLine; line ++)
                    {
                        int lineStart = textBox.GetCharacterIndexFromLineIndex(line);

                        if(isRemove) { DoRemoveTabSpacesAt(lineStart); }
                        else { DoAddTabSpacesAt(lineStart); }

                    }

                    int startIndex = textBox.GetCharacterIndexFromLineIndex(startLine);
                    int lastLineLength = textBox.GetLineLength(endLine);
                    int endLineIndex = textBox.GetCharacterIndexFromLineIndex(endLine);

                    int newLineLength = Environment.NewLine.Length;
                    if(lastLineLength >= newLineLength)
                    {
                        string newLineCandidate = textBox.Text.Substring(endLineIndex + lastLineLength - newLineLength, newLineLength);

                        if(newLineCandidate == Environment.NewLine)
                        {
                            lastLineLength -= newLineLength;
                        }
                    }

                    textBox.Select(startIndex, (endLineIndex + lastLineLength) - startIndex);
                }
                else
                {
                    DoAddTabSpacesAt(textBox.CaretIndex);
                }

                // It seems that GetLineText can throw an System.ExecutionEngineException
                // if you execute the code to move the scroll before invoking OnContentsChanged,
                // as the event handlers can invoke this method.

                textBox.ScrollToVerticalOffset(previousScrollOffset);

                e.Handled = true;
            }
            else if (e.Key == Key.Return)
            {
                // Utils.Log("Detected return");

                double previousScrollOffset = textBox.VerticalOffset;

                int lineIndex = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                string lineText = textBox.GetLineText(lineIndex);

                int lastTabEquivalent = FindLastTabEquivalent(lineText);

                string? tabPrefix = null;
                if (lastTabEquivalent >= 0) { tabPrefix = lineText.Substring(0, lastTabEquivalent); }

                int p = textBox.CaretIndex;
                string newLineText = Environment.NewLine + (tabPrefix ?? "");

                ignoreChanges = true;
                textBox.Text = textBox.Text.Insert(p, newLineText);
                textBox.CaretIndex = p + newLineText.Length;
                ignoreChanges = false;

                ContentChange c = new();
                c.Offset = p;
                c.Added = newLineText.Length;
                c.AddedText = newLineText;
                c.Removed = 0;
                long time = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                c.DeltaTime = time - lastChangeTime;

                lastChangeTime = time;

                Utils.Log("Change Offset:" + c.Offset + " Added: " + c.Added + " Removed: " + c.Removed + " Text: " + c.AddedText);

                OnContentsChanged?.Invoke(c);

                // It seems that GetLineText can throw an System.ExecutionEngineException
                // if you execute the code to move the scroll before invoking OnContentsChanged,
                // as the event handlers can invoke this method.

                textBox.ScrollToVerticalOffset(previousScrollOffset);

                int line = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                if (line > textBox.GetLastVisibleLineIndex())
                {
                    double lineHeight = 0;
                    if (textBox.Text.Length > 0) { lineHeight = textBox.GetRectFromCharacterIndex(0).Height; }
                }

                e.Handled = true;
            }
        }

        int FindLastTabEquivalent(string lineText)
        {
            int i = 0;
            bool found = false;
            int lastTabEquivalent = -1;

            while (i < lineText.Length && !found)
            {
                int j = 0;
                bool isTabEquivalent = false;
                while (j < Constants.tabEquivalents.Length && !isTabEquivalent)
                {
                    if (lineText[i] == Constants.tabEquivalents[j]) { isTabEquivalent = true; }
                    else { j++; }
                }

                if (!isTabEquivalent) { found = true; lastTabEquivalent = i; }
                else
                {
                    i++;
                }
            }

            return lastTabEquivalent;
        }

        void OnSelectionChanged(object sender, RoutedEventArgs e)
        {
            UpdateInfoBar();
            UpdateEditMenu();
            UpdateToolsMenu();
            UpdateOverlay();

        }

        void UpdateEditMenu()
        {
            if (loaded)
            {
                window.EditMenu.IsEnabled = true;
                window.UndoMenuAction.IsEnabled = textBox.CanUndo;
                window.RedoMenuAction.IsEnabled = textBox.CanRedo;
                window.CutMenuAction.IsEnabled = (textBox.SelectionLength > 0);
                window.CopyMenuAction.IsEnabled = (textBox.SelectionLength > 0);
                window.PasteMenuAction.IsEnabled = (SharedClipboard.Content != null);
                window.GotoLineMenuAction.IsEnabled = true;
                window.RepeatFindMenuAction.IsEnabled = (lastSearch != null);
            }
            else
            {
                window.EditMenu.IsEnabled = false;
            }
        }

        void UpdateToolsMenu()
        {
            if (loaded)
            {
                window.LLMContextualQuestion1Action.IsEnabled = (textBox.SelectionLength > 0);
                window.LLMContextualQuestion2Action.IsEnabled = (textBox.SelectionLength > 0);
            }
            else
            {
                window.LLMContextualQuestion1Action.IsEnabled = false;
                window.LLMContextualQuestion2Action.IsEnabled = false;
            }
        }

        void UpdateOverlay()
        {
            if (!loaded || !currentLineEnabled || textBox.SelectionLength > 0)
            {
                overlayCurrentLine.Visibility = Visibility.Collapsed;
            }
            else
            {
                int currentLine = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                if (currentLine < textBox.GetFirstVisibleLineIndex() || currentLine > textBox.GetLastVisibleLineIndex())
                {
                    overlayCurrentLine.Visibility = Visibility.Collapsed;
                }
                else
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
                    {
                        double elementTop;
                        double elementLeft;
                        double elementWidth;
                        double elementHeight;

                        int currentLineCharIndex = textBox.GetCharacterIndexFromLineIndex(currentLine);
                        Rect currentLineRect = textBox.GetRectFromCharacterIndex(currentLineCharIndex);

                        elementLeft = clipLeft;
                        elementWidth = clipRight - clipLeft;

                        Point textBoxPoint = new(0, currentLineRect.Top);
                        Point screenPoint = textBox.PointToScreen(textBoxPoint);
                        Point canvasPoint = overlay.PointFromScreen(screenPoint);

                        elementTop = canvasPoint.Y;
                        elementHeight = currentLineRect.Height;

                        if (elementTop < clipTop)
                        {
                            double overflowTop = clipTop - elementTop;
                            elementTop += overflowTop;
                            elementHeight -= overflowTop;
                        }

                        if (elementTop + elementHeight > clipBottom)
                        {
                            double overflowBottom = (elementTop + elementHeight) - clipBottom;
                            elementHeight -= overflowBottom;
                        }

                        if (elementWidth > 0 && elementHeight > 0)
                        {
                            overlayCurrentLine.Width = elementWidth;
                            overlayCurrentLine.Height = elementHeight;

                            Canvas.SetLeft(overlayCurrentLine, elementLeft);
                            Canvas.SetTop(overlayCurrentLine, elementTop);

                            overlayCurrentLine.Visibility = Visibility.Visible;
                        }
                        else
                        {
                            overlayCurrentLine.Visibility = Visibility.Collapsed;
                        }

                    }
                    else
                    {
                        overlayCurrentLine.Visibility = Visibility.Collapsed;
                    }


                }

            }

            

        }

        internal void OnScrollChanged(double verticalOffset)
        {
            lineNumbersTextBox.ScrollToVerticalOffset(verticalOffset);
            UpdateOverlay();
        }

        internal void OnShortcutCopy()
        {
            if (loaded)
            {
                if (textBox.SelectionLength > 0) { DoCopyOrCut(false); }
            }
        }

        internal void OnShortcutCut()
        {
            if (loaded)
            {
                if (textBox.SelectionLength > 0) { DoCopyOrCut(true); }
            }
        }

        internal void OnShortcutPaste()
        {
            if (loaded)
            {
                DoPaste();
            }
        }

        internal void OnShortcutFind()
        {
            if (loaded)
            {
                DoFind();
            }
        }

        internal void OnShortcutGoto()
        {
            if (loaded)
            {
                DoGoto();
            }
        }

        internal void OnShortcutUndo()
        {
            if(loaded)
            {
                DoUndo();
            }
        }

        internal void OnShortcutRedo()
        {
            if(loaded)
            {
                DoRedo();
            }
        }

        internal void OnShortcutRepeatFind()
        {
            if (loaded)
            {
                DoRepeatFind();
            }
        }

    }
}
