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

        public bool ShowMatchingBrackets
        {
            set
            {
                window.Settings.SetInt("ShowMatchingBrackets", value ? 1 : 0);
                matchingBracketsEnabled = value;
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

        enum EditState
        {
            normal,
            selectingArea,
            areaSelected
        }

        EditState editState;

        StringBuilder shiftBlockStringBuilder;

        StringBuilder overlayAreaSelectStringBuilder;

        const double overlayEpsilon = 0.1;

        public FileEditor(MainWindow _window)
        {
            DataObject.AddPastingHandler(_window.FileEditorTextBox, OnFileContentsPaste);
            DataObject.AddCopyingHandler(_window.FileEditorTextBox, OnFileContentsCopy);

            _window.FileEditorTextBox.ContextMenu = null;

            _window.FileEditorTextBox.TextChanged += OnTextBoxTextChanged;
            _window.FileEditorTextBox.PreviewKeyDown += OnKeyDown;
            _window.FileEditorTextBox.PreviewKeyUp += OnKeyUp;
            _window.FileEditorTextBox.PreviewMouseLeftButtonDown += OnMouseLeftButtonDown;
            _window.FileEditorTextBox.PreviewMouseLeftButtonUp += OnMouseLeftButtonUp;
            _window.FileEditorTextBox.PreviewMouseMove += OnMouseMove;
            _window.FileEditorTextBox.SelectionChanged += OnSelectionChanged;
            _window.FileEditorTextBox.PreviewLostKeyboardFocus += OnFocusLost;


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

            editState = EditState.normal;

            loaded = false;
            loadedFilePath = "";

            lastSearch = null;
            lastSearchIsCaseSensitive = false;

            lineNumbersEnabled = (window.Settings.GetInt("ShowLineNumbers", 1) != 0);
            UpdateLineNumbers();
            lineNumbersStringBuilder = new();
            lineNumbersPreviousCount = 0;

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

            shiftBlockStringBuilder = new();

            overlayAreaSelectStringBuilder = new();

            UpdateOverlay();

            UpdateInfoBar();
            UpdateLineNumbers();

            UpdateEditMenu();
            UpdateToolsMenu();
        }

        private void OnFocusLost(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (editState == EditState.selectingArea || editState == EditState.areaSelected) { e.Handled = true;  }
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

            textBox.Focus();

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

        void SetEditState(EditState _state)
        {
            if (_state == EditState.selectingArea)
            {
                textBox.CaretBrush = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
                textBox.SelectionOpacity = 0;
                OverlayVirtualCursorsClear();
            }
            else if (_state == EditState.normal)
            {
                textBox.CaretBrush = textBox.Foreground;
                textBox.SelectionOpacity = Constants.editorSelectionDefaultOpacity;

                OverlayVirtualCursorsClear();
            }

            editState = _state;

            UpdateInfoBar();

        }


        void UpdateInfoBar()
        {
            if (loaded)
            {
                if (editState == EditState.normal)
                {
                    int line = textBox.GetLineIndexFromCharacterIndex(textBox.CaretIndex);
                    int count = textBox.LineCount;
                    int column = textBox.CaretIndex - textBox.GetCharacterIndexFromLineIndex(line);

                    if (textBox.SelectionLength > 0) { infoBar.Content = String.Format(" Seleccionados {0:0} carácteres", textBox.SelectionLength); }
                    else { infoBar.Content = String.Format("Línea {0:0} Columna {1:0} Total líneas {2:0}", line + 1, column + 1, count); }
                }
                else if (editState == EditState.selectingArea || editState == EditState.areaSelected)
                {
                    int rows = overlaySelectAreaEndRow - overlaySelectAreaStartRow + 1;
                    int columns = overlaySelectAreaEndColumn - overlaySelectAreaStartColumn;
                    infoBar.Content = String.Format("Seleccionadas {0:0} filas y {1:0} columnas", rows, columns);
                }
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
            if (textBox.CanUndo)
            {
                textBox.Undo();
            }
        }

        void DoRedo()
        {
            if (textBox.CanRedo)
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

        void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!Keyboard.IsKeyDown(Key.LeftAlt) && !Keyboard.IsKeyDown(Key.RightAlt))
            {
                if (editState == EditState.selectingArea) { SetEditState(EditState.areaSelected); }
            }
        }

        void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
            {
                Utils.Log("Selecting area");

                Size characterSize = OverlayCalculateColumnAndRowSize();
                Point origin = OverlayTextOrigin();

                Point p = e.GetPosition(textBox);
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


                SetEditState(EditState.selectingArea);


                UpdateOverlay();

                e.Handled = true;
            }
            else
            {
                SetEditState(EditState.normal);
            }
        }



        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
            {
                if (editState == EditState.selectingArea)
                {
                    Size characterSize = OverlayCalculateColumnAndRowSize();
                    Point origin = OverlayTextOrigin();

                    Point p = e.GetPosition(textBox);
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

                    UpdateOverlay();
                    UpdateInfoBar();

                    e.Handled = true;

                }

                e.Handled = true;
            }
        }

        void OnKeyUp(object sender, KeyEventArgs e)
        {

            if (e.SystemKey == Key.LeftAlt || e.Key == Key.RightAlt)
            {
                if(editState == EditState.selectingArea)
                {
                    Utils.Log("Selected area");
                    SetEditState(EditState.areaSelected);
                    UpdateInfoBar();

                    e.Handled = true;
                }
            }


        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (editState == EditState.selectingArea)
            {

                if (e.Key== Key.Escape)
                {
                    SetEditState(EditState.normal);
                    e.Handled = true;
                }

            }
            else if (editState == EditState.areaSelected)
            {
                string? addedCharacter = null;

                if (e.Key != Key.Delete && e.Key != Key.Back && e.Key != Key.Return)
                {
                    addedCharacter = FileEditorUtils.KeyEventToString(e);
                }

                bool deleteCharacter = (overlaySelectAreaStartColumn == overlaySelectAreaEndColumn) &&
                                        (e.Key == Key.Delete || e.Key == Key.Back) && overlaySelectAreaStartColumn > 0;

                if (e.Key == Key.Escape || e.Key == Key.Return)
                {
                    SetEditState(EditState.normal);
                    e.Handled = true;
                }
                else if (e.Key == Key.Delete || e.Key == Key.Back || addedCharacter != null)
                {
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
                        else if(overlaySelectAreaStartColumn > 0)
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

                    UpdateOverlay();

                    e.Handled = true;
                }
                else if(e.Key != Key.LeftShift && e.Key != Key.RightShift)
                {
                    textBox.CaretIndex = textBox.GetCharacterIndexFromLineIndex(overlaySelectAreaEndRow) + overlaySelectAreaEndColumn;
                    textBox.SelectionLength = 0;
                    SetEditState(EditState.normal);
                }

            }
            
            if (editState == EditState.normal)
            {
                if (e.Key == Key.Tab)
                {
                    bool isLeft = (e.KeyboardDevice.IsKeyDown(Key.LeftShift) || e.KeyboardDevice.IsKeyDown(Key.RightShift));

                    double previousScrollOffset = textBox.VerticalOffset;

                    if (textBox.SelectionLength > 0)
                    {
                        shiftBlockStringBuilder.Clear();

                        int blockStartLine = textBox.GetLineIndexFromCharacterIndex(textBox.SelectionStart);
                        int blockStartCharacterIndex = textBox.GetCharacterIndexFromLineIndex(blockStartLine);
                        int blockEndLine = textBox.GetLineIndexFromCharacterIndex(textBox.SelectionStart + textBox.SelectionLength);
                        int blockEndLineCharacterIndex = textBox.GetCharacterIndexFromLineIndex(blockEndLine);
                        string endLineText = textBox.GetLineText(blockEndLine);
                        bool hasNewLine = endLineText.EndsWith(Environment.NewLine);
                        int endLineLength = endLineText.Length - (hasNewLine ? Environment.NewLine.Length : 0);
                        int blockLength = blockEndLineCharacterIndex + endLineLength - blockStartCharacterIndex;

                        String[] lines = textBox.Text.Substring(blockStartCharacterIndex, blockLength).Split(Environment.NewLine);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (!isLeft)
                            {
                                shiftBlockStringBuilder.Append(Constants.tabAsSpaces);
                                shiftBlockStringBuilder.Append(lines[i]);
                            }
                            else
                            {
                                int firstNonSpace = BlockShiftFindFirstNonSpaceInLine(lines[i]);

                                int spacesLength = Math.Min(firstNonSpace, Constants.tabAsSpaces.Length);
                                if (spacesLength > 0)
                                { shiftBlockStringBuilder.Append(lines[i], spacesLength, lines[i].Length - spacesLength); }
                                else
                                {
                                    shiftBlockStringBuilder.Append(lines[i]);
                                }

                            }

                            if (i < lines.Length - 1) { shiftBlockStringBuilder.Append(Environment.NewLine); }
                        }

                        textBox.Select(blockStartCharacterIndex, blockLength);
                        textBox.SelectedText = shiftBlockStringBuilder.ToString();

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

        void UpdateOverlay()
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

        int BlockShiftFindFirstNonSpaceInLine(string line)
        {
            int firstNonSpace = -1;
            int j = 0;
            while (j < line.Length && firstNonSpace < 0)
            {
                if (line.ElementAt(j) != ' ') { firstNonSpace = j; }
                else { j++; }
            }

            if (firstNonSpace < 0) { firstNonSpace = line.Length; }

            return firstNonSpace;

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
            if (loaded)
            {
                DoUndo();
            }
        }

        internal void OnShortcutRedo()
        {
            if (loaded)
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
