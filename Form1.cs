using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Outline;
using PdfSharp.Pdf;
using PdfSharp.Drawing;

namespace eBookOrganizer
{
    public partial class Form1 : Form
    {
        private DataTable bookDataTable = new DataTable();
        private readonly SemaphoreSlim _throttler = new SemaphoreSlim(4);
        private static readonly HttpClient _openLibraryClient = new HttpClient { BaseAddress = new Uri("https://openlibrary.org/"), Timeout = TimeSpan.FromMinutes(5) };
        private static readonly HttpClient _ollimaClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) }; // Shared client for Ollima
        private CancellationTokenSource _cancellationTokenSource;
        private int _processedCount;
        private int _skippedCount;
        private int _failedCount;
        private int _errorCount;
        private int _totalFiles;
        private DateTime _processingStartTime;
        private readonly object _statsLock = new object();
        private readonly SemaphoreSlim _csvWriteSemaphore = new SemaphoreSlim(1, 1);
        private System.Windows.Forms.Timer _statsUpdateTimer;

        // Thread-safe semaphore for PDF reading operations (configurable)
        // Tune for your system: 1 = conservative, 2-3 = balanced, 4+ = aggressive
        private static readonly SemaphoreSlim _pdfReadingSemaphore = new SemaphoreSlim(2, 2);

        // ===== COMPILED REGEX PATTERNS (Performance Optimization) =====
        // These are compiled once at startup, not on every use (~10-15% perf improvement)
        private static readonly Regex IsbnRegexPattern = new Regex(
            @"(?:ISBN(?:-1[03])?[:\s]?)?" +
            @"(?=" +
            @"(?:\d[\s-]?){9}[\dX]|" +
            @"(?:97[89][\s-]?)(?:\d[\s-]?){9}\d" +
            @")" +
            @"\b((?:\d[\s-]?){9}[\dX]|(?:97[89][\s-]?)?(?:\d[\s-]?){9}\d)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex NumericOnlyRegex = new Regex(@"^\d+$", RegexOptions.Compiled);
        private static readonly Regex DoubleSpaceRegex = new Regex(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Regex TrailingPunctuationRegex = new Regex(@"[\s\-:;,]+$", RegexOptions.Compiled);
        private static readonly Regex DuplicateUnderscoresRegex = new Regex("_+", RegexOptions.Compiled);
        private static readonly Regex InvalidSpecialCharsRegex = new Regex(@"^[_\-\.]+$", RegexOptions.Compiled);
        private static readonly Regex MetadataPageRegex = new Regex(@"^(cover|contents?|index|preface|foreword|introduction|bibliography|references|appendix)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Feature flag to control file moving behavior (now configurable via UI).
        private bool _isCategoryMovingEnabled = false;
        private bool _skipStrictNameFiltering = false;

        // In-memory cache for ISBN data.
        private readonly Dictionary<string, OpenLibraryBook> _isbnCache = new Dictionary<string, OpenLibraryBook>();
        private readonly string _cacheFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "isbn_cache.csv");

        // In-memory cache for AI analysis results.
        private readonly Dictionary<string, BookInfo> _aiCache = new Dictionary<string, BookInfo>();
        private readonly string _aiCacheFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ai_cache.csv");

        // In-memory cache for correctly processed file paths.
        private readonly HashSet<string> _processedFilesCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string _processedFilesCachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "processed_files_cache.txt");
        private readonly object _processedFilesCacheLock = new object();

        // Configuration files
        private readonly string _configFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
        private readonly string _blockedTitlesFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "blocked_titles.txt");

        // Blocked titles list (loaded from file, customizable)
        private HashSet<string> _customBlockedTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // NEW: PDF Preview on Hover
        private PictureBox _previewPictureBox;
        private Dictionary<string, Bitmap> _pdfPreviewCache = new Dictionary<string, Bitmap>();
        private string _lastHoveredFilePath = null;
        private System.Windows.Forms.Timer _previewHideTimer;

        public Form1()
        {
            InitializeComponent();
            LoadBlockedTitles();  // NEW: Load custom blocked titles
            LoadSettings();       // NEW: Load persisted settings
            LoadIsbnCache();
            LoadAiCache();
            LoadProcessedFilesCache();
            SetupDataGridView();
            SetupEventHandlers();
            SetupStatsTimer();
            InitializePdfPreview();  // NEW: Setup PDF preview
            UpdateButtonStates(false); // Set initial state
        }

        private static string NormalizeAlphaNum(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var sb = new StringBuilder();
            foreach (char c in input)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Extracts ISBN from filename (expected to be at the end, optionally with .pdf extension).
        /// Format: "Title - Author - ISBN.pdf" or similar where ISBN is at the end before extension.
        /// </summary>
        private string ExtractIsbnFromFilename(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;
            string fileName = Path.GetFileNameWithoutExtension(filePath);
            
            // Look for ISBN pattern at the end of filename (10 or 13 digits, may have hyphens or spaces)
            var matches = IsbnRegexPattern.Matches(fileName);
            if (matches.Count > 0)
            {
                // Get the last ISBN found (most likely to be the actual ISBN if filename has multiple)
                string isbnRaw = matches[matches.Count - 1].Groups[1].Value;
                // Normalize: remove spaces and hyphens
                return isbnRaw.Replace(" ", "").Replace("-", "");
            }
            return null;
        }

        private bool FilenameEndsWithIsbn(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string fileName = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(fileName)) return false;

            // Look for ISBN pattern
            var matches = IsbnRegexPattern.Matches(fileName);
            if (matches.Count == 0) return false;

            // Get the last ISBN found
            var lastMatch = matches[matches.Count - 1];
            int matchEnd = lastMatch.Index + lastMatch.Length;

            // ISBN must be at the very end of the filename (within 1 char for potential whitespace)
            // Check if the last match ends at or very near the end of the filename
            return matchEnd >= fileName.TrimEnd().Length - 1;
        }

        /// <summary>
        /// Checks if the filename already contains valid ISBN info that matches the looked-up ISBN.
        /// If so, the book is already correctly named and can be skipped.
        /// </summary>
        private bool FilenameHasMatchingIsbn(string filePath, string ollamaIsbn, string openLibraryIsbn)
        {
            string filenameIsbn = ExtractIsbnFromFilename(filePath);
            if (string.IsNullOrWhiteSpace(filenameIsbn) || filenameIsbn == "Not Found")
                return false;

            // Check if filename ISBN matches either ollama or open library ISBN
            if (!string.IsNullOrWhiteSpace(ollamaIsbn) && NormalizeAlphaNum(filenameIsbn) == NormalizeAlphaNum(ollamaIsbn))
                return true;

            if (!string.IsNullOrWhiteSpace(openLibraryIsbn) && NormalizeAlphaNum(filenameIsbn) == NormalizeAlphaNum(openLibraryIsbn))
                return true;

            return false;
        }

        /// <summary>
        /// Improved matching that prevents false positives from short/generic titles.
        /// Requires meaningful overlap and validates match quality.
        /// When _skipStrictNameFiltering is true, uses more lenient matching (useful for 2nd pass).
        /// </summary>
        private bool IsFilenameMatchTitleOrIsbn(string filePath, string aiTitle, string isbnTitle)
        {
            // Blocked title never matches
            if (IsBlockedTitle(aiTitle) || IsBlockedTitle(isbnTitle))
                return false;

            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string fileNameNoExt = Path.GetFileNameWithoutExtension(filePath) ?? string.Empty;

            string normFile = NormalizeAlphaNum(fileNameNoExt);
            string normAiTitle = NormalizeAlphaNum(aiTitle ?? string.Empty);
            string normIsbnTitle = NormalizeAlphaNum(isbnTitle ?? string.Empty);

            if (string.IsNullOrEmpty(normFile)) return false;

            // When skipping strict filtering, be more lenient (useful for 2nd pass)
            if (_skipStrictNameFiltering)
            {
                // Require minimum match length (just 3 chars or 20% of filename)
                int lenientMinMatchLength = Math.Max(3, normFile.Length / 5);
                bool aiTitleMatch = EvaluateTitleMatch(normFile, normAiTitle, lenientMinMatchLength);
                bool isbnTitleMatch = EvaluateTitleMatch(normFile, normIsbnTitle, lenientMinMatchLength);
                return aiTitleMatch || isbnTitleMatch;
            }

            // Strict filtering: require minimum meaningful match length (at least 5 chars or 30% of filename)
            int minMatchLength = Math.Max(5, normFile.Length / 3);

            bool aiTitleMatch2 = EvaluateTitleMatch(normFile, normAiTitle, minMatchLength);
            bool isbnTitleMatch2 = EvaluateTitleMatch(normFile, normIsbnTitle, minMatchLength);

            return aiTitleMatch2 || isbnTitleMatch2;
        }

        /// <summary>
        /// Evaluates if a title matches a filename with quality checks.
        /// </summary>
        private bool EvaluateTitleMatch(string filename, string title, int minMatchLength)
        {
            if (string.IsNullOrEmpty(title) || title.Length < minMatchLength)
                return false;

            // Calculate overlap length
            int overlapLength = 0;
            if (filename.Contains(title))
            {
                overlapLength = title.Length;
            }
            else if (title.Contains(filename))
            {
                overlapLength = filename.Length;
            }
            else
            {
                // Check for partial match by finding the longest common substring
                overlapLength = LongestCommonSubstringLength(filename, title);
            }

            // Require meaningful overlap
            if (overlapLength < minMatchLength)
                return false;

            // Additional validation: check that overlap represents 60%+ of the shorter string
            int shorterLength = Math.Min(filename.Length, title.Length);
            return overlapLength >= (shorterLength * 0.6);
        }

        /// <summary>
        /// Finds the longest common substring length between two strings.
        /// </summary>
        private int LongestCommonSubstringLength(string s1, string s2)
        {
            int[,] table = new int[s1.Length + 1, s2.Length + 1];
            int maxLength = 0;

            for (int i = 1; i <= s1.Length; i++)
            {
                for (int j = 1; j <= s2.Length; j++)
                {
                    if (s1[i - 1] == s2[j - 1])
                    {
                        table[i, j] = table[i - 1, j - 1] + 1;
                        maxLength = Math.Max(maxLength, table[i, j]);
                    }
                }
            }
            return maxLength;
        }

        private void SetupStatsTimer()
        {
            _statsUpdateTimer = new System.Windows.Forms.Timer
            {
                Interval = 1000 // Update every second
            };
            _statsUpdateTimer.Tick += (sender, e) => UpdateStatsLabels();
        }

        private void UpdateButtonStates(bool isProcessing)
        {
            // Directory selection is disabled while processing.
            btnSelectDirectory.Enabled = !isProcessing;
            txtDirectory.Enabled = !isProcessing;

            // Cancel is only enabled during processing.
            btnCancel.Enabled = isProcessing;

            // Other actions are disabled if processing or if the directory is invalid.
            bool canProcess = !isProcessing && !string.IsNullOrWhiteSpace(txtDirectory.Text) && bookDataTable.Rows.Count > 0;
            btnProcessBooks.Enabled = canProcess;
            
            // Apply Changes is only enabled if not processing, directory is valid, and at least one book is checked for processing
            bool hasCheckedBooks = bookDataTable.AsEnumerable().Any(row => Convert.ToBoolean(row["Process"]));
            btnApplyChanges.Enabled = canProcess && hasCheckedBooks;
            
            btnClearAiCache.Enabled = !isProcessing && !string.IsNullOrWhiteSpace(txtDirectory.Text);
        }

        private void LoadPdfFilesFromDirectory(string directory)
        {
            bookDataTable.Clear();
            Log("Scanning for PDF files...");

            var pdfFiles = Directory.GetFiles(directory, "*.pdf", SearchOption.AllDirectories);
            int totalFound = pdfFiles.Length;
            int alreadyHasIsbn = 0;
            int previouslyProcessed = 0;

            progressBar1.Maximum = totalFound;
            progressBar1.Value = 0;

            foreach (var file in pdfFiles)
            {
                // Skip files that already have ISBN in the filename
                if (FilenameEndsWithIsbn(file))
                {
                    alreadyHasIsbn++;
                    continue;
                }

                if (_processedFilesCache.Contains(file))
                {
                    previouslyProcessed++;
                    continue;
                }

                var row = bookDataTable.NewRow();
                row["Process"] = false;
                row["OriginalFileName"] = Path.GetFileName(file);
                row["Status"] = "Queued";
                row["OriginalFilePath"] = file;
                bookDataTable.Rows.Add(row);
            }

            // Reset counters - they will be set when processing starts
            _totalFiles = bookDataTable.Rows.Count;
            _processedCount = 0;
            _skippedCount = 0;
            _failedCount = 0;
            _errorCount = 0;

            // Set progress bar to match queued files only
            progressBar1.Maximum = _totalFiles;
            progressBar1.Value = 0;

            Log($"Found {totalFound} total PDF files. Skipped {previouslyProcessed} previously processed, {alreadyHasIsbn} already have ISBN in filename. Queued {bookDataTable.Rows.Count} files for processing.");
            UpdateStatsLabels();
            UpdateButtonStates(false);
        }

        private void LoadIsbnCache()
        {
            if (!File.Exists(_cacheFilePath)) return;

            try
            {
                var lines = File.ReadAllLines(_cacheFilePath);
                foreach (var line in lines.Skip(1)) // Skip header row
                {
                    // Simple CSV parsing that handles quoted fields
                    var parts = ParseCsvLine(line);
                    if (parts.Length >= 3)
                    {
                        string isbn = parts[0];
                        string title = parts[1];
                        string author = parts[2];

                        if (!_isbnCache.ContainsKey(isbn))
                        {
                            _isbnCache.Add(isbn, new OpenLibraryBook
                            {
                                title = title,
                                authors = new List<OpenLibraryAuthor> { new OpenLibraryAuthor { name = author } }
                            });
                        }
                    }
                }
                Log($"Loaded {_isbnCache.Count} items from ISBN cache.");
            }
            catch (Exception ex)
            {
                Log($"Error loading ISBN cache: {ex.Message}");
            }
        }

        private async void SaveToIsbnCache(string isbn, OpenLibraryBook book)
        {
            await _csvWriteSemaphore.WaitAsync();
            try
            {
                // Ensure header exists
                if (!File.Exists(_cacheFilePath))
                {
                    File.WriteAllText(_cacheFilePath, "\"ISBN\",\"Title\",\"Author\"" + Environment.NewLine);
                }

                // Properly escape CSV fields by wrapping all fields in quotes and escaping internal quotes
                string title = book.title?.Replace("\"", "\"\"") ?? "";
                string author = book.authors?.FirstOrDefault()?.name?.Replace("\"", "\"\"") ?? "";

                File.AppendAllText(_cacheFilePath, $"\"{isbn}\",\"{title}\",\"{author}\"{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                Log($"Error saving to ISBN cache: {ex.Message}");
            }
            finally
            {
                _csvWriteSemaphore.Release();
            }
        }
        private void LoadAiCache()
        {
            if (!File.Exists(_aiCacheFilePath)) return;

            try
            {
                var lines = File.ReadAllLines(_aiCacheFilePath);
                foreach (var line in lines.Skip(1)) // Skip header
                {
                    // Simple CSV parsing that handles quoted fields
                    var parts = ParseCsvLine(line);
                    if (parts.Length >= 8)
                    {
                        string filePath = parts[0];
                        if (!_aiCache.ContainsKey(filePath))
                        {
                            _aiCache.Add(filePath, new BookInfo
                            {
                                title = parts[1],
                                title_confidence = int.Parse(parts[2]),
                                author = parts[3],
                                category = parts[4],
                                category_confidence = int.Parse(parts[5]),
                                edition = parts[6],
                                isbn = parts[7]
                            });
                        }
                    }
                }
                Log($"Loaded {_aiCache.Count} items from AI cache.");
            }
            catch (Exception ex)
            {
                Log($"Error loading AI cache: {ex.Message}");
            }
        }

        private void LoadProcessedFilesCache()
        {
            if (!File.Exists(_processedFilesCachePath)) return;

            try
            {
                var lines = File.ReadAllLines(_processedFilesCachePath);
                lock (_processedFilesCacheLock)
                {
                    foreach (var line in lines)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            _processedFilesCache.Add(line);
                        }
                    }
                }
                Log($"Loaded {_processedFilesCache.Count} items from processed files cache.");
            }
            catch (Exception ex)
            {
                Log($"Error loading processed files cache: {ex.Message}");
            }
        }

        private async void AddToProcessedFilesCache(string filePath)
        {
            lock (_processedFilesCacheLock)
            {
                if (_processedFilesCache.Contains(filePath))
                {
                    return; // Already cached
                }
                _processedFilesCache.Add(filePath);
            }

            await _csvWriteSemaphore.WaitAsync();
            try
            {
                File.AppendAllText(_processedFilesCachePath, filePath + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Log($"Error saving to processed files cache: {ex.Message}");
            }
            finally
            {
                _csvWriteSemaphore.Release();
            }
        }

        /// <summary>
        /// Loads the blocked titles list from blocked_titles.txt (one title per line, case-insensitive).
        /// This allows users to customize which titles are blocked from auto-processing.
        /// </summary>
        private void LoadBlockedTitles()
        {
            _customBlockedTitles.Clear();

            if (!File.Exists(_blockedTitlesFilePath))
            {
                // Create default blocked titles file if it doesn't exist
                CreateDefaultBlockedTitlesFile();
                return;
            }

            try
            {
                var lines = File.ReadAllLines(_blockedTitlesFilePath);
                foreach (var line in lines)
                {
                    var trimmed = line.Trim().ToLowerInvariant();
                    if (!string.IsNullOrWhiteSpace(trimmed) && !trimmed.StartsWith("#"))
                    {
                        // Normalize to no-spaces format for matching
                        var normalized = Regex.Replace(trimmed, @"\s+", "");
                        _customBlockedTitles.Add(normalized);
                    }
                }
                Log($"Loaded {_customBlockedTitles.Count} custom blocked titles.");
            }
            catch (Exception ex)
            {
                Log($"Error loading blocked titles: {ex.Message}");
            }
        }

        private void CreateDefaultBlockedTitlesFile()
        {
            try
            {
                var defaultTitles = new[]
                {
                    "# Blocked Titles Configuration",
                    "# One title per line (case-insensitive, spaces ignored)",
                    "# Lines starting with # are comments",
                    "# ",
                    "# Examples:",
                    "# Ophthalmic Anaesthesia",
                    "# Error",
                    "# Unknown"
                };
                File.WriteAllLines(_blockedTitlesFilePath, defaultTitles);
            }
            catch { }
        }

        /// <summary>
        /// Loads application settings from settings.json.
        /// Includes category moving flag and other user preferences.
        /// </summary>
        private void LoadSettings()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    var json = File.ReadAllText(_configFilePath);
                    var settings = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

                    if (settings != null)
                    {
                        if (settings.TryGetValue("EnableCategoryMoving", out var catMoving))
                            _isCategoryMovingEnabled = catMoving.GetBoolean();

                        if (settings.TryGetValue("SkipStrictNameFiltering", out var skipStrict))
                            _skipStrictNameFiltering = skipStrict.GetBoolean();

                        if (settings.TryGetValue("OllamaUrl", out var ollamaUrl) && txtOllamaUrl != null)
                            txtOllamaUrl.Text = ollamaUrl.GetString() ?? "";

                        if (settings.TryGetValue("OllamaModel", out var ollamaModel) && txtOllamaModel != null)
                            txtOllamaModel.Text = ollamaModel.GetString() ?? "";

                        // Sync checkbox state with loaded setting
                        if (chkEnableCategoryMoving != null)
                            chkEnableCategoryMoving.Checked = _isCategoryMovingEnabled;

                        if (chkSkipStrictNameFiltering != null)
                            chkSkipStrictNameFiltering.Checked = _skipStrictNameFiltering;

                        Log("Settings loaded successfully.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Error loading settings: {ex.Message}");
                // Use defaults
                _isCategoryMovingEnabled = false;
            }
        }

        /// <summary>
        /// Saves application settings to settings.json for persistence across sessions.
        /// </summary>
        private void SaveSettings()
        {
            try
            {
                var settings = new Dictionary<string, object>
                {
                    { "EnableCategoryMoving", _isCategoryMovingEnabled },
                    { "SkipStrictNameFiltering", _skipStrictNameFiltering },
                    { "OllamaUrl", txtOllamaUrl?.Text ?? "" },
                    { "OllamaModel", txtOllamaModel?.Text ?? "" }
                };

                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configFilePath, json);
            }
            catch (Exception ex)
            {
                Log($"Error saving settings: {ex.Message}");
            }
        }

        private void BtnClearAiCache_Click(object sender, EventArgs e)
        {
            try
            {
                // Clear the in-memory AI cache first.
                _aiCache.Clear();

                // Delete the AI cache file from disk if it exists.
                if (File.Exists(_aiCacheFilePath))
                {
                    File.Delete(_aiCacheFilePath);
                }

                Log("AI cache has been successfully cleared.");

                // Clear the in-memory processed files cache.
                lock (_processedFilesCacheLock)
                {
                    _processedFilesCache.Clear();
                }

                // Delete the processed files cache file from disk.
                if (File.Exists(_processedFilesCachePath))
                {
                    File.Delete(_processedFilesCachePath);
                }
                Log("Processed files cache has been successfully cleared.");

            }
            catch (Exception ex)
            {
                Log($"An error occurred while clearing the caches: {ex.Message}");
            }
        }
        private async void SaveToAiCache(string filePath, BookInfo bookInfo)
        {
            await _csvWriteSemaphore.WaitAsync();
            try
            {
                if (!File.Exists(_aiCacheFilePath))
                {
                    File.WriteAllText(_aiCacheFilePath, "\"FilePath\",\"Title\",\"TitleConfidence\",\"Author\",\"Category\",\"CategoryConfidence\",\"Edition\",\"ISBN\"" + Environment.NewLine);
                }

                // Properly escape CSV fields by wrapping all fields in quotes and escaping internal quotes
                string escapedFilePath = filePath?.Replace("\"", "\"\"") ?? "";
                string escapedTitle = bookInfo.title?.Replace("\"", "\"\"") ?? "";
                string escapedAuthor = bookInfo.author?.Replace("\"", "\"\"") ?? "";
                string escapedCategory = bookInfo.category?.Replace("\"", "\"\"") ?? "";
                string escapedEdition = bookInfo.edition?.Replace("\"", "\"\"") ?? "";
                string escapedIsbn = bookInfo.isbn?.Replace("\"", "\"\"") ?? "";

                var line = $"\"{escapedFilePath}\",\"{escapedTitle}\",\"{bookInfo.title_confidence}\",\"{escapedAuthor}\",\"{escapedCategory}\",\"{bookInfo.category_confidence}\",\"{escapedEdition}\",\"{escapedIsbn}\"";

                File.AppendAllText(_aiCacheFilePath, line + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Log($"Error saving to AI cache: {ex.Message}");
            }
            finally
            {
                _csvWriteSemaphore.Release();
            }
        }
        private void SetupEventHandlers()
        {
            btnSelectDirectory.Click += BtnSelectDirectory_Click;
            btnProcessBooks.Click += BtnProcessBooks_Click;
            btnApplyChanges.Click += BtnApplyChanges_Click;
            btnCancel.Click += BtnCancel_Click;
            dataGridView1.CellValueChanged += DataGridView1_CellValueChanged;
            btnClearAiCache.Click += BtnClearAiCache_Click;
            this.FormClosing += (s, e) => SaveSettings();  // Save settings on app close
            
            // NEW: PDF preview hover and click handlers
            dataGridView1.CellMouseClick += DataGridView1_CellMouseClick;
            dataGridView1.MouseMove += DataGridView1_MouseMove;
            dataGridView1.MouseLeave += DataGridView1_MouseLeave;
        }

        // NEW: Initialize PDF preview picture box
        private void InitializePdfPreview()
        {
            _previewPictureBox = new PictureBox
            {
                Width = 250,
                Height = 350,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom,
                Visible = false,
                BackColor = System.Drawing.Color.LightGray
            };
            
            this.Controls.Add(_previewPictureBox);
            _previewPictureBox.BringToFront();
            
            // Setup timer to hide preview after mouse leave
            _previewHideTimer = new System.Windows.Forms.Timer
            {
                Interval = 100  // Check every 100ms if mouse is still over grid
            };
            _previewHideTimer.Tick += (s, e) =>
            {
                var mousePos = dataGridView1.PointToClient(System.Windows.Forms.Cursor.Position);
                if (!dataGridView1.ClientRectangle.Contains(mousePos) && _previewPictureBox.Visible)
                {
                    _previewPictureBox.Visible = false;
                    _previewHideTimer.Stop();
                }
            };
        }

        // NEW: Handle cell click on OriginalFileName to open PDF
        private void DataGridView1_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            
            var columnName = dataGridView1.Columns[e.ColumnIndex].Name;
            if (columnName != "OriginalFileName") return;
            
            try
            {
                var row = ((DataRowView)dataGridView1.Rows[e.RowIndex].DataBoundItem).Row;
                string filePath = row["OriginalFilePath"].ToString();
                
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = filePath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                Log($"Error opening PDF: {ex.Message}");
            }
        }

        // NEW: Handle mouse move to show enlarged PDF preview (only on CoverImage column)
        private void DataGridView1_MouseMove(object sender, MouseEventArgs e)
        {
            var hitTest = dataGridView1.HitTest(e.X, e.Y);
            if (hitTest.RowIndex < 0 || hitTest.ColumnIndex < 0) return;
            
            // Only show preview when hovering over CoverImage column
            var columnName = dataGridView1.Columns[hitTest.ColumnIndex].Name;
            if (columnName != "CoverImage")
            {
                // Hide preview if we moved away from CoverImage column
                if (_previewPictureBox.Visible)
                {
                    _previewPictureBox.Visible = false;
                    _lastHoveredFilePath = null;
                }
                return;
            }
            
            try
            {
                var row = ((DataRowView)dataGridView1.Rows[hitTest.RowIndex].DataBoundItem).Row;
                string filePath = row["OriginalFilePath"].ToString();
                
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                    return;
                
                if (_lastHoveredFilePath == filePath) return;  // Already showing this preview
                
                _lastHoveredFilePath = filePath;
                
                // Get or load preview image
                Bitmap previewImage = null;
                if (!_pdfPreviewCache.TryGetValue(filePath, out previewImage))
                {
                    previewImage = ExtractPdfFirstPageImage(filePath);
                    if (previewImage != null)
                        _pdfPreviewCache[filePath] = previewImage;
                }
                
                if (previewImage != null)
                {
                    // Resize to enlarged preview size (250x350)
                    var enlargedImage = ResizeImage(previewImage, 250, 350);
                    
                    // Position preview near mouse, adjust to stay on screen
                    int x = e.X + dataGridView1.Left + 20;
                    int y = e.Y + dataGridView1.Top + 20;
                    
                    // Keep preview on screen
                    if (x + _previewPictureBox.Width > this.ClientSize.Width)
                        x = this.ClientSize.Width - _previewPictureBox.Width - 10;
                    if (y + _previewPictureBox.Height > this.ClientSize.Height)
                        y = this.ClientSize.Height - _previewPictureBox.Height - 10;
                    
                    _previewPictureBox.Image = enlargedImage;
                    _previewPictureBox.Location = new System.Drawing.Point(x, y);
                    _previewPictureBox.Visible = true;
                    
                    if (!_previewHideTimer.Enabled)
                        _previewHideTimer.Start();
                }
            }
            catch (Exception ex)
            {
                Log($"Error loading PDF preview: {ex.Message}");
            }
        }

        // NEW: Handle mouse leave to hide preview
        private void DataGridView1_MouseLeave(object sender, EventArgs e)
        {
            _previewPictureBox.Visible = false;
            _previewHideTimer.Stop();
            _lastHoveredFilePath = null;
        }

        // NEW: Extract embedded images from PDF first page (actual cover/first page image)
        // Returns full-size image for enlargement preview
        private Bitmap ExtractPdfFirstPageImage(string pdfPath)
        {
            try
            {
                // Use PdfPig to extract images from the first page
                using (var document = UglyToad.PdfPig.PdfDocument.Open(pdfPath))
                {
                    if (document.NumberOfPages == 0) 
                    {
                        Log($"DEBUG: PDF has 0 pages: {Path.GetFileName(pdfPath)}");
                        return null;
                    }
                    
                    var page = document.GetPage(1);
                    var images = page.GetImages().ToList();
                    
                    Log($"DEBUG: Found {images.Count} images on page 1 of {Path.GetFileName(pdfPath)}");
                    
                    if (images.Any())
                    {
                        // Sort images by size (larger ones are usually the cover)
                        var largestImage = images.OrderByDescending(img => img.WidthInSamples * img.HeightInSamples).First();
                        Log($"DEBUG: Using largest image: {largestImage.WidthInSamples}x{largestImage.HeightInSamples}");
                        
                        try
                        {
                            // Try to get raw image bytes (Span<byte> needs to be converted to array)
                            var imageBytes = largestImage.RawBytes;
                            Log($"DEBUG: Image bytes length: {imageBytes.Length}");
                            
                            if (imageBytes.Length > 0)
                            {
                                using (var ms = new System.IO.MemoryStream(imageBytes.ToArray()))
                                {
                                    var img = System.Drawing.Image.FromStream(ms);
                                    Log($"DEBUG: Successfully loaded image from stream: {img.Width}x{img.Height}");
                                    
                                    // Clone the image so it survives the stream disposal
                                    var clone = new Bitmap(img.Width, img.Height);
                                    using (var g = System.Drawing.Graphics.FromImage(clone))
                                    {
                                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                        g.DrawImageUnscaled(img, 0, 0);
                                    }
                                    Log($"DEBUG: Successfully cloned image");
                                    return clone;
                                }
                            }
                            else
                            {
                                Log($"DEBUG: Image bytes empty");
                            }
                        }
                        catch (Exception innerEx)
                        {
                            Log($"DEBUG: Error converting image bytes: {innerEx.Message}");
                        }
                    }
                    else
                    {
                        Log($"DEBUG: No images found on first page of {Path.GetFileName(pdfPath)}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Error extracting PDF image: {ex.Message}");
            }
            
            return null;
        }

        // NEW: Create a thumbnail version of the image for grid display (60x80)
        private Bitmap CreateThumbnail(System.Drawing.Image image)
        {
            try
            {
                const int thumbWidth = 60;
                const int thumbHeight = 80;
                
                double scale = Math.Min((double)thumbWidth / image.Width, (double)thumbHeight / image.Height);
                int newWidth = (int)(image.Width * scale);
                int newHeight = (int)(image.Height * scale);
                
                var thumbnail = new Bitmap(thumbWidth, thumbHeight);
                using (var g = System.Drawing.Graphics.FromImage(thumbnail))
                {
                    g.Clear(System.Drawing.Color.White);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    
                    // Center the image
                    int x = (thumbWidth - newWidth) / 2;
                    int y = (thumbHeight - newHeight) / 2;
                    
                    g.DrawImage(image, x, y, newWidth, newHeight);
                }
                
                return thumbnail;
            }
            catch
            {
                return null;
            }
        }

        // NEW: Resize image to fit in specified dimensions while maintaining aspect ratio
        private Bitmap ResizeImage(System.Drawing.Image image, int maxWidth, int maxHeight)
        {
            try
            {
                double scale = Math.Min((double)maxWidth / image.Width, (double)maxHeight / image.Height);
                int newWidth = (int)(image.Width * scale);
                int newHeight = (int)(image.Height * scale);
                
                // Create canvas with white background (clean, no text overlays)
                var canvas = new Bitmap(maxWidth, maxHeight);
                using (var g = System.Drawing.Graphics.FromImage(canvas))
                {
                    g.Clear(System.Drawing.Color.White);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    
                    // Center the image
                    int x = (maxWidth - newWidth) / 2;
                    int y = (maxHeight - newHeight) / 2;
                    
                    g.DrawImage(image, x, y, newWidth, newHeight);
                }
                
                return canvas;
            }
            catch
            {
                return null;
            }
        }

        // Create a placeholder error image (red X on gray background)
        private Bitmap CreateErrorImage(int width, int height)
        {
            var errorImage = new Bitmap(width, height);
            using (var g = Graphics.FromImage(errorImage))
            {
                // Fill background with light gray
                g.Clear(Color.LightGray);
                
                // Draw red X
                using (var redPen = new Pen(Color.Red, 3))
                {
                    redPen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    redPen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    
                    // Draw diagonal lines
                    g.DrawLine(redPen, 0, 0, width, height);
                    g.DrawLine(redPen, width, 0, 0, height);
                }
            }
            return errorImage;
        }

        // NEW: Create a simple fallback preview
        private Bitmap CreateSimplePreview(string filename)
        {
            var bitmap = new Bitmap(250, 350);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.Clear(System.Drawing.Color.LightGray);
                var fontBold = new System.Drawing.Font("Arial", 12, System.Drawing.FontStyle.Bold);
                var font = new System.Drawing.Font("Arial", 9);
                var brush = new System.Drawing.SolidBrush(System.Drawing.Color.Black);
                var grayBrush = new System.Drawing.SolidBrush(System.Drawing.Color.DarkGray);
                
                g.DrawString("PDF Preview", fontBold, brush, new System.Drawing.PointF(20, 140));
                g.DrawString(Path.GetFileName(filename), font, grayBrush, new System.Drawing.PointF(10, 180));
                g.DrawString("(Unable to render page)", font, grayBrush, new System.Drawing.PointF(10, 210));
            }
            return bitmap;
        }

        /// <summary>
        /// Event handler for Enable Category Moving checkbox
        /// </summary>
        private void ChkEnableCategoryMoving_CheckedChanged(object sender, EventArgs e)
        {
            _isCategoryMovingEnabled = chkEnableCategoryMoving.Checked;
            SaveSettings();
            Log($"Category moving: {(_isCategoryMovingEnabled ? "ENABLED" : "DISABLED")}");
        }

        private void ChkSkipStrictNameFiltering_CheckedChanged(object sender, EventArgs e)
        {
            _skipStrictNameFiltering = chkSkipStrictNameFiltering.Checked;
            SaveSettings();
            Log($"Strict name filtering: {(_skipStrictNameFiltering ? "SKIPPED" : "ENFORCED")}");
        }

        /// <summary>
        /// Event handler for Reload Blocked Titles button
        /// </summary>
        private void BtnReloadBlockedTitles_Click(object sender, EventArgs e)
        {
            LoadBlockedTitles();
            Log($"Blocked titles reloaded.");
        }

        /// <summary>
        /// Event handler for Edit Blocked Titles button
        /// </summary>
        private void BtnOpenBlockedTitlesFile_Click(object sender, EventArgs e)
        {
            try
            {
                // Create default file if it doesn't exist
                if (!File.Exists(_blockedTitlesFilePath))
                    CreateDefaultBlockedTitlesFile();

                // Open the file with default text editor
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = _blockedTitlesFilePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Log($"Error opening blocked titles file: {ex.Message}");
            }
        }

        private void DataGridView1_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            // When a cell is changed, dynamically update the NewFileName
            if (e.RowIndex < 0) return;

            var row = ((DataRowView)dataGridView1.Rows[e.RowIndex].DataBoundItem).Row;
            var columnName = dataGridView1.Columns[e.ColumnIndex].Name;

            // Check if a relevant column was changed
            if (columnName == "Title" || columnName == "Edition" || columnName == "ISBN")
            {
                UpdateFileNameForRow(row);
            }
            
            // If the Process column was changed, update button states
            if (columnName == "Process")
            {
                UpdateButtonStates(false);
            }

            // If ForceRename was toggled, re-evaluate whether the row should be processed
            if (columnName == "ForceRename")
            {
                EvaluateAutoProcessForRow(row);
                UpdateButtonStates(false);
            }
        }

        private void UpdateFileNameForRow(DataRow row)
        {
            string title = row["Title"].ToString();
            string edition = row["Edition"].ToString();
            string isbn = row["ISBN"].ToString();

            row["NewFileName"] = SanitizeFileName(BuildNewFileName(title, edition, isbn));
            // Re-evaluate whether this row should be auto-processed
            EvaluateAutoProcessForRow(row);
        }

        private void EvaluateAutoProcessForRow(DataRow row)
        {
            // Do not auto-select Process unless filename matches title/ISBN or ForceRename is set and confidence is adequate
            try
            {
                string originalPath = row.Table.Columns.Contains("OriginalFilePath") ? row["OriginalFilePath"].ToString() : string.Empty;
                string aiTitle = row.Table.Columns.Contains("Title") ? row["Title"].ToString() : string.Empty;
                string isbnTitle = row.Table.Columns.Contains("IsbnTitle") ? row["IsbnTitle"].ToString() : string.Empty;
                bool force = row.Table.Columns.Contains("ForceRename") && Convert.ToBoolean(row["ForceRename"]);

                // Check if title is blocked
                bool isBlocked = IsBlockedTitle(aiTitle) || IsBlockedTitle(isbnTitle);
                if (isBlocked)
                {
                    // For blocked titles, only process if force is true
                    if (row.Table.Columns.Contains("Process"))
                    {
                        row.SetField("Process", force);
                    }
                    return;
                }

                bool filenameMatches = IsFilenameMatchTitleOrIsbn(originalPath, aiTitle, isbnTitle);

                // Only allow auto process if filename matches AND confidence was set high earlier. If ForceRename is set, allow user to process.
                bool confidenceOk = false;
                if (row.Table.Columns.Contains("TitleConfidence"))
                {
                    var confRaw = row["TitleConfidence"].ToString().Replace("%", "");
                    if (int.TryParse(confRaw, out int confVal))
                    {
                        confidenceOk = confVal >= 90;
                    }
                }

                // Default: do not auto-set "Process"
                if (!row.Table.Columns.Contains("Process")) return;

                if (force)
                {
                    row.SetField("Process", true);
                    return;
                }

                if (filenameMatches && confidenceOk)
                {
                    row.SetField("Process", true);
                }
                else
                {
                    row.SetField("Process", false);
                }
            }
            catch
            {
                // If anything goes wrong, avoid auto-processing
                if (row.Table.Columns.Contains("Process"))
                {
                    try { row.SetField("Process", false); } catch { }
                }
            }
        }
        private void SetupDataGridView()
        {
            bookDataTable.Columns.Add("Process", typeof(bool));
            // Allow user to force a rename even if automatic checks don't match
            bookDataTable.Columns.Add("ForceRename", typeof(bool));
            bookDataTable.Columns.Add("OriginalFileName", typeof(string));
            // NEW: Picture column for thumbnails
            bookDataTable.Columns.Add("CoverImage", typeof(Bitmap));
            bookDataTable.Columns.Add("Title", typeof(string));
            bookDataTable.Columns.Add("TitleConfidence", typeof(string));
            bookDataTable.Columns.Add("IsbnTitle", typeof(string)); // Title from ISBN lookup
            bookDataTable.Columns.Add("Author", typeof(string));
            bookDataTable.Columns.Add("Edition", typeof(string));
            bookDataTable.Columns.Add("ISBN", typeof(string));
            bookDataTable.Columns.Add("NewFileName", typeof(string));
            bookDataTable.Columns.Add("OpenLibraryCategory", typeof(string));  // NEW: Open Library subjects-based category
            bookDataTable.Columns.Add("NewCategory", typeof(string));
            bookDataTable.Columns.Add("CategoryConfidence", typeof(string));
            bookDataTable.Columns.Add("Status", typeof(string));
            bookDataTable.Columns.Add("OriginalFilePath", typeof(string));

            dataGridView1.DataSource = bookDataTable;

            dataGridView1.Columns["OriginalFileName"].ReadOnly = true;
            dataGridView1.Columns["CoverImage"].ReadOnly = true;  // NEW: Read-only image column
            dataGridView1.Columns["Status"].ReadOnly = true;
            dataGridView1.Columns["OriginalFilePath"].Visible = false; // Hide this internal-use column
            dataGridView1.Columns["ForceRename"].HeaderText = "Force Rename";
            dataGridView1.Columns["ForceRename"].ToolTipText = "Force this file to be renamed even if the filename doesn't match the detected title/ISBN.";
            
            // NEW: Configure cover image column for proper display
            var coverImageCol = dataGridView1.Columns["CoverImage"];
            coverImageCol.HeaderText = "Cover";
            coverImageCol.Width = 70;  // Fixed width for thumbnails
            coverImageCol.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            
            // Set row height to accommodate images
            dataGridView1.RowTemplate.Height = 80;
            
            // Use Fill mode for better column sizing and to use available space.
            dataGridView1.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        }

        private void Log(string message)
        {
            if (logTextBox.InvokeRequired)
            {
                logTextBox.Invoke(new Action(() => Log(message)));
            }
            else
            {
                logTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
                logTextBox.ScrollToCaret();
            }
        }

        private void BtnSelectDirectory_Click(object sender, EventArgs e)
        {
            if (folderBrowserDialog1.ShowDialog() == DialogResult.OK)
            {
                txtDirectory.Text = folderBrowserDialog1.SelectedPath;
                Log($"Directory selected: {txtDirectory.Text}");
                toolStripStatusLabel1.Text = "Scanning for PDF files...";
                LoadPdfFilesFromDirectory(txtDirectory.Text); // Auto-load files
            }
        }

        private void UpdateStatsLabels()
        {
            if (InvokeRequired)
            {
                Invoke(new Action(UpdateStatsLabels));
                return;
            }

            lock (_statsLock)
            {
                // Calculate percentage
                double percentage = _totalFiles > 0 ? (double)_processedCount / _totalFiles * 100 : 0;
                
                // Calculate time estimates
                string timeInfo = "";
                string statusBarText = "Ready";
                
                if (_processedCount > 0 && _processingStartTime != default(DateTime))
                {
                    var elapsed = DateTime.Now - _processingStartTime;
                    var avgTimePerBook = elapsed.TotalSeconds / _processedCount;
                    var remainingBooks = _totalFiles - _processedCount;
                    var estimatedTimeRemaining = TimeSpan.FromSeconds(avgTimePerBook * remainingBooks);
                    var estimatedCompletion = DateTime.Now.Add(estimatedTimeRemaining);
                    
                    timeInfo = $" | Avg: {avgTimePerBook:F1}s/book | ETA: {estimatedCompletion:HH:mm:ss}";
                    statusBarText = $"Processing: {percentage:F1}% complete | Avg: {avgTimePerBook:F1}s/book | ETA: {estimatedCompletion:HH:mm:ss}";
                }
                else if (_totalFiles > 0)
                {
                    statusBarText = $"{_totalFiles} files loaded";
                }
                
                // Update the main stats labels (keep these for detailed breakdown)
                lblProgressStats.Text = $"Progress: {_processedCount}/{_totalFiles} ({percentage:F1}%){timeInfo}";
                lblCorrectCount.Text = $"Skipped: {_skippedCount}";
                lblFailedCount.Text = $"Failed: {_failedCount}";
                lblErrorCount.Text = $"Errors: {_errorCount}";
                
                // Update status bar with summary information
                toolStripStatusLabel1.Text = statusBarText;
                
                // Update progress bar (ensure it doesn't exceed maximum)
                if (_processedCount <= progressBar1.Maximum)
                {
                    progressBar1.Value = _processedCount;
                }
                else
                {
                    progressBar1.Value = progressBar1.Maximum;
                }
            }
        }

        private async void BtnProcessBooks_Click(object sender, EventArgs e)
        {
            if (bookDataTable.Rows.Count == 0)
            {
                Log("No files to process. Please select a directory with PDF files first.");
                return;
            }

            UpdateButtonStates(true);
            Log("Starting to process PDF files...");
            toolStripStatusLabel1.Text = "Starting to process PDF files...";
            
            // Reset counters for this processing run (only count remaining files)
            _totalFiles = bookDataTable.Rows.Count;
            _processedCount = 0;
            _skippedCount = 0;
            _failedCount = 0;
            _errorCount = 0;
            
            // Reset progress bar to match remaining files
            progressBar1.Maximum = _totalFiles;
            progressBar1.Value = 0;
            
            Log($"Processing {_totalFiles} remaining files...");
            
            // Initialize processing start time
            _processingStartTime = DateTime.Now;
            
            // Start the stats update timer
            _statsUpdateTimer.Start();

            _cancellationTokenSource = new CancellationTokenSource();
            var token = _cancellationTokenSource.Token;

            var rowsToProcess = bookDataTable.Rows.Cast<DataRow>().ToList();

            try
            {
                Log("Using single file processing mode.");
                await Parallel.ForEachAsync(rowsToProcess, new ParallelOptions { CancellationToken = token }, async (row, cancellationToken) =>
                {
                    await ProcessSingleBook(row, cancellationToken);
                });

                Log("All PDF files have been processed.");
                toolStripStatusLabel1.Text = "Processing complete";
            }
            catch (OperationCanceledException)
            {
                Log("Processing was canceled by the user.");
                toolStripStatusLabel1.Text = "Processing canceled";
            }
            finally
            {
                // Stop the stats update timer
                _statsUpdateTimer.Stop();
                
                // Final stats update
                UpdateStatsLabels();
                
                UpdateButtonStates(false);
                _cancellationTokenSource.Dispose();
            }
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            _cancellationTokenSource?.Cancel();
            _statsUpdateTimer?.Stop();
        }

        private string StripIsbnFromTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return title;

            // Remove patterns like "(isbn ...)" or "(ISBN ...)" from the title
            string cleaned = Regex.Replace(title, @"\s*\(isbn\s+[0-9-\s]+\)", "", RegexOptions.IgnoreCase);
            
            // Also remove patterns like "- isbn ..." at the end
            cleaned = Regex.Replace(cleaned, @"\s*-\s*isbn\s+[0-9-\s]*$", "", RegexOptions.IgnoreCase);
            
            // Remove standalone "isbn unknown" or similar
            cleaned = Regex.Replace(cleaned, @"\s*(isbn\s+unknown|unknown\s+isbn|isbn\s+not\s+found)\s*", "", RegexOptions.IgnoreCase);
            
            // Clean up any trailing spaces/dashes/punctuation
            cleaned = cleaned.TrimEnd(' ', '-', '_', '.');
            
            return cleaned;
        }

        private string BuildNewFileName(string title, string edition, string isbn)
        {
            var fileNameBuilder = new StringBuilder();
            fileNameBuilder.Append(title);

            if (!string.IsNullOrWhiteSpace(edition) &&
                !edition.Equals("1st", StringComparison.OrdinalIgnoreCase) &&
                !edition.Equals("first", StringComparison.OrdinalIgnoreCase))
            {
                // Check if the edition string already contains "Edition" before appending it.
                if (edition.EndsWith("Edition", StringComparison.OrdinalIgnoreCase))
                {
                    fileNameBuilder.Append($" - {edition}");
                }
                else
                {
                    fileNameBuilder.Append($" - {edition} Edition");
                }
            }

            // Only include ISBN if it's not empty/unknown, and normalize it (remove dashes)
            if (!string.IsNullOrWhiteSpace(isbn) && isbn != "Not Found" && isbn != "Unknown")
            {
                // Normalize ISBN: remove all dashes and spaces
                string normalizedIsbn = Regex.Replace(isbn, @"[\s-]+", "");
                fileNameBuilder.Append($" (isbn {normalizedIsbn})");
            }

            fileNameBuilder.Append(".pdf");

            return fileNameBuilder.ToString();
        }
        private void CleanUpEmptyDirectories(string startLocation)
        {
            try
            {
                foreach (var directory in Directory.GetDirectories(startLocation, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                {
                    // Check if the directory is empty
                    if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        try
                        {
                            Directory.Delete(directory);
                            Log($"Cleaned up empty directory: {directory}");
                        }
                        catch (Exception ex)
                        {
                            Log($"Could not delete empty directory {directory}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"An error occurred during empty directory cleanup: {ex.Message}");
            }
        }
        private async Task ProcessSingleBook(DataRow row, CancellationToken token)
        {
            await _throttler.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();

                string filePath = row["OriginalFilePath"].ToString();
                UpdateRow(row, r => r.SetField("Status", "Extracting text..."));

                (string textContent, string metadataTitle, string metadataAuthor, IReadOnlyList<BookmarkNode> bookmarks) = await ExtractInfoFromPdfAsync(filePath, token);
                if (string.IsNullOrWhiteSpace(textContent))
                {
                    UpdateRow(row, r => r.SetField("Status", "Failed: Could not extract text."));
                    Interlocked.Increment(ref _failedCount);
                    return;
                }

                BookInfo ollamaInfo;
                string error = null;

                // Check AI cache first, now that text is extracted.
                if (_aiCache.TryGetValue(filePath, out var cachedInfo))
                {
                    ollamaInfo = cachedInfo;
                    UpdateRow(row, r => r.SetField("Status", "Using cached AI data..."));
                }
                else
                {
                    token.ThrowIfCancellationRequested();
                    UpdateRow(row, r => r.SetField("Status", "Analyzing with AI..."));
                    (ollamaInfo, error) = await GetBookInfoFromOllama(textContent, FindIsbn(textContent), metadataTitle, metadataAuthor, token);

                    if (ollamaInfo != null)
                    {
                        // Save the new result to the cache.
                        _aiCache[filePath] = ollamaInfo;
                        SaveToAiCache(filePath, ollamaInfo);
                    }
                }

                if (ollamaInfo == null)
                {
                    UpdateRow(row, r => r.SetField("Status", error ?? "Failed: AI analysis failed."));
                    Interlocked.Increment(ref _failedCount);
                    return;
                }

                token.ThrowIfCancellationRequested();
                UpdateRow(row, r => r.SetField("Status", "Verifying with ISBN lookup..."));
                string finalIsbn = !string.IsNullOrWhiteSpace(ollamaInfo.isbn) ? ollamaInfo.isbn : FindIsbn(textContent);
                OpenLibraryBook isbnInfo = await GetBookInfoFromOpenLibraryAsync(finalIsbn, token);

                string bestTitle = isbnInfo?.title ?? ollamaInfo.title;
                string bestAuthor = isbnInfo?.authors?.FirstOrDefault()?.name ?? ollamaInfo.author;

                // Clean the book title before using it
                bestTitle = CleanBookTitle(bestTitle, bestAuthor);

                // Check if title is blocked
                bool isBlockedTitle = IsBlockedTitle(bestTitle);
                if (isBlockedTitle)
                {
                    ollamaInfo.title_confidence = 0;
                }

                // Log bookmarks now that we have the definitive title.
                if (bookmarks != null && bookmarks.Any())
                {
                    LogBookmarks(bookmarks, "", bestTitle);
                }

                // NEW: Extract category from Open Library subjects
                string openLibraryCategory = null;
                if (isbnInfo?.subjects != null && isbnInfo.subjects.Count > 0)
                {
                    openLibraryCategory = ConvertOpenLibrarySubjectsToCategory(isbnInfo.subjects);
                    if (!string.IsNullOrEmpty(openLibraryCategory))
                        openLibraryCategory = SanitizePath(openLibraryCategory);
                }

                string rawCategory = ollamaInfo.category ?? "Uncategorized";
                string newCategory = ValidateCategoryPath(rawCategory);
                newCategory = SanitizePath(newCategory);
                string newFileName = SanitizeFileName(BuildNewFileName(StripIsbnFromTitle(bestTitle), ollamaInfo.edition ?? "", finalIsbn));

                // Check if the book is already perfectly organized and should be removed from the grid
                string currentFileNameNoExt = Path.GetFileNameWithoutExtension(filePath);
                string newFileNameNoExt = Path.GetFileNameWithoutExtension(newFileName);
                string currentDir = Path.GetDirectoryName(filePath);
                string expectedCategoryDir = Path.Combine(txtDirectory.Text, newCategory);

                bool titleMatches = string.Equals(currentFileNameNoExt, newFileNameNoExt, StringComparison.OrdinalIgnoreCase);
                bool categoryMatches = string.Equals(currentDir, expectedCategoryDir, StringComparison.OrdinalIgnoreCase);

                bool noChangesNeeded;
                if (_isCategoryMovingEnabled)
                {
                    // Require both title and category to match
                    noChangesNeeded = titleMatches && categoryMatches;
                }
                else
                {
                    // Only require title to match
                    noChangesNeeded = titleMatches;
                }

                if (noChangesNeeded)
                {
                    AddToProcessedFilesCache(filePath); // Add to cache since it's already correct
                    UpdateRow(row, r => r.Table.Rows.Remove(r));
                    Log($"Skipping '{Path.GetFileName(filePath)}' (already organized, no changes needed).");
                    Interlocked.Increment(ref _skippedCount);
                    return;
                }

                // NEW: Extract and cache cover image thumbnail
                Bitmap coverImage = null;
                try
                {
                    if (!_pdfPreviewCache.TryGetValue(filePath, out coverImage))
                    {
                        coverImage = ExtractPdfFirstPageImage(filePath);
                        if (coverImage != null)
                            _pdfPreviewCache[filePath] = coverImage;
                    }
                }
                catch (Exception ex)
                {
                    Log($"Could not load cover image: {ex.Message}");
                }

                UpdateRow(row, r =>
                {
                    // NEW: Set thumbnail image (or error image if extraction failed)
                    Bitmap displayImage = coverImage ?? CreateErrorImage(60, 80);
                    if (displayImage != null)
                    {
                        Bitmap thumbnail = (coverImage != null) ? CreateThumbnail(coverImage) : displayImage;
                        if (thumbnail != null)
                            r.SetField("CoverImage", thumbnail);
                    }
                    
                    r.SetField("Title", bestTitle);
                    r.SetField("TitleConfidence", $"{ollamaInfo.title_confidence}%");
                    r.SetField("IsbnTitle", isbnInfo?.title ?? "Not Found");
                    r.SetField("Author", bestAuthor);
                    r.SetField("Edition", ollamaInfo.edition ?? "");
                    r.SetField("ISBN", finalIsbn);
                    r.SetField("OpenLibraryCategory", openLibraryCategory ?? "Not Found");  // NEW: Show Open Library subjects-based category
                    r.SetField("NewCategory", newCategory);
                    // MODIFIED: Show 0% confidence if category is Uncategorized
                    int categoryConfidence = (newCategory == "Uncategorized") ? 0 : ollamaInfo.category_confidence;
                    r.SetField("CategoryConfidence", $"{categoryConfidence}%");
                    r.SetField("NewFileName", newFileName);
                    r.SetField("Status", "Completed");
                    // Decide whether to auto-select this file for processing.
                    bool confidenceOk = (ollamaInfo.title_confidence >= 90 && !_isCategoryMovingEnabled) || (ollamaInfo.title_confidence >= 90 && ollamaInfo.category_confidence >= 90 && _isCategoryMovingEnabled);
                    bool force = false;
                    try { force = r.Table.Columns.Contains("ForceRename") && Convert.ToBoolean(r["ForceRename"]); } catch { }

                    bool filenameMatches = false;
                    try
                    {
                        filenameMatches = IsFilenameMatchTitleOrIsbn(row.Table.Columns.Contains("OriginalFilePath") ? row["OriginalFilePath"].ToString() : filePath, ollamaInfo.title, isbnInfo?.title);
                    }
                    catch { filenameMatches = false; }

                    // Check if filename already has the correct ISBN (book is already correctly named)
                    bool filenameHasCorrectIsbn = FilenameHasMatchingIsbn(filePath, ollamaInfo.isbn, isbnInfo?.title);
                    if (filenameHasCorrectIsbn)
                    {
                        Log($"File '{Path.GetFileName(filePath)}' already has correct ISBN in filename - marking as complete.");
                        r.SetField("Process", false); // No need to rename
                        r.SetField("Status", "Already Correct");
                    }
                    else if (isBlockedTitle)
                    {
                        // For blocked titles, only process if force is true
                        r.SetField("Process", force);
                    }
                    else if (confidenceOk && (filenameMatches || force))
                    {
                        r.SetField("Process", true);
                        // Update button states since a book was automatically checked for processing
                        Invoke(new Action(() => UpdateButtonStates(false)));
                    }
                });
                
                Log($"Successfully processed: {Path.GetFileName(filePath)}");
            }
            catch (Exception ex)
            {
                UpdateRow(row, r => r.SetField("Status", "Error"));
                Log($"An error occurred while processing {row["OriginalFileName"]}: {ex.Message}");
                Interlocked.Increment(ref _errorCount);
            }
            finally
            {
                Interlocked.Increment(ref _processedCount);
                _throttler.Release();
            }
        }
        private void UpdateRow(DataRow row, Action<DataRow> updateAction)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => updateAction(row)));
            }
            else
            {
                updateAction(row);
            }
        }

        private async Task<(string text, string title, string author, IReadOnlyList<BookmarkNode> bookmarks)> ExtractInfoFromPdfAsync(string filePath, CancellationToken token)
        {
            await _pdfReadingSemaphore.WaitAsync(token);
            try
            {
                return await Task.Run(() => ExtractInfoFromPdf(filePath), token);
            }
            finally
            {
                _pdfReadingSemaphore.Release();
            }
        }

        private (string text, string title, string author, IReadOnlyList<BookmarkNode> bookmarks) ExtractInfoFromPdf(string filePath)
        {
            try
            {
                using (var pdf = UglyToad.PdfPig.PdfDocument.Open(filePath, new ParsingOptions { UseLenientParsing = true }))
                {
                    string metadataTitle = pdf.Information.Title;
                    string metadataAuthor = pdf.Information.Author;

                    // Get bookmarks to return them for later processing.
                    pdf.TryGetBookmarks(out var bookmarks);

                    var textBuilder = new StringBuilder();
                    int pageCount = pdf.NumberOfPages;

                    // Extract from the first 10 pages
                    foreach (var page in pdf.GetPages().Take(10))
                    {
                        textBuilder.Append(page.Text);
                    }

                    // Extract from the last 5 pages if the document is long enough
                    if (pageCount > 15)
                    {
                        for (int i = Math.Max(11, pageCount - 4); i <= pageCount; i++)
                        {
                            textBuilder.Append(pdf.GetPage(i).Text);
                        }
                    }

                    return (textBuilder.ToString(), metadataTitle, metadataAuthor, bookmarks?.Roots);
                }
            }
            catch (Exception ex)
            {
                Log($"Error extracting info from {Path.GetFileName(filePath)}: {ex.Message}");
                Debug.WriteLine($"Error extracting info from {filePath}: {ex.Message}");
                return (null, null, null, null);
            }
        }

        private void LogBookmarks(IReadOnlyList<BookmarkNode> nodes, string prefix, string bookTitle)
        {
            foreach (var node in nodes)
            {
                // Build the path string in the requested format: {chapter} - {sub-chapter}
                string currentPath = string.IsNullOrEmpty(prefix)
                    ? $"{{{node.Title}}}"
                    : $"{prefix} - {{{node.Title}}}";

                // The PageNumber property exists directly on the BookmarkNode.
                Debug.WriteLine($"[{bookTitle}] {currentPath}");

                // If it has children, continue traversing deeper.
                if (node.Children.Any())
                {
                    LogBookmarks(node.Children, currentPath, bookTitle);
                }
            }
        }

        private string FindIsbn(string text)
        {
            // Uses pre-compiled regex pattern for better performance
            var match = IsbnRegexPattern.Match(text);

            if (match.Success)
            {
                // Clean up the matched string by removing hyphens and whitespace
                string cleaned = Regex.Replace(match.Groups[1].Value, @"[\s-]+", "").ToUpper();

                // Validate and normalize the ISBN
                string normalized = NormalizeIsbn(cleaned);
                if (!string.IsNullOrEmpty(normalized))
                    return normalized;
            }

            return "Not Found";
        }

        /// <summary>
        /// Validates and normalizes an ISBN string to standard format.
        /// Returns normalized ISBN-13 format (13 digits) or ISBN-10 format.
        /// </summary>
        private string NormalizeIsbn(string isbn)
        {
            if (string.IsNullOrWhiteSpace(isbn))
                return null;

            isbn = Regex.Replace(isbn, @"[\s-]+", "").ToUpper();

            // ISBN-10 format (10 digits or 9 digits + X)
            if (Regex.IsMatch(isbn, @"^\d{9}[\dX]$"))
            {
                // Validate ISBN-10 checksum
                if (IsValidIsbn10(isbn))
                    return isbn;
            }

            // ISBN-13 format (13 digits, typically starting with 978 or 979)
            if (Regex.IsMatch(isbn, @"^(?:97[89])?\d{10}$"))
            {
                // Try to convert ISBN-10 to ISBN-13 if needed
                if (isbn.Length == 10)
                    isbn = ConvertIsbn10To13(isbn);

                if (isbn.Length == 13 && IsValidIsbn13(isbn))
                    return isbn;
            }

            // If we have 13 digits but no 978/979 prefix, still try to validate
            if (isbn.Length == 13 && Regex.IsMatch(isbn, @"^\d{13}$"))
            {
                if (IsValidIsbn13(isbn))
                    return isbn;
            }

            return isbn; // Return as-is if validation fails (better than nothing)
        }

        private bool IsValidIsbn10(string isbn)
        {
            if (!Regex.IsMatch(isbn, @"^\d{9}[\dX]$"))
                return false;

            int sum = 0;
            for (int i = 0; i < 9; i++)
            {
                sum += (10 - i) * (isbn[i] - '0');
            }

            char checkChar = isbn[9];
            int checkDigit = checkChar == 'X' ? 10 : checkChar - '0';
            return (sum + checkDigit) % 11 == 0;
        }

        private bool IsValidIsbn13(string isbn)
        {
            if (!Regex.IsMatch(isbn, @"^\d{13}$"))
                return false;

            int sum = 0;
            for (int i = 0; i < 12; i++)
            {
                int digit = isbn[i] - '0';
                sum += (i % 2 == 0) ? digit : digit * 3;
            }

            int checkDigit = (10 - (sum % 10)) % 10;
            return checkDigit == (isbn[12] - '0');
        }

        private string ConvertIsbn10To13(string isbn10)
        {
            if (!Regex.IsMatch(isbn10, @"^\d{9}[\dX]$"))
                return null;

            // ISBN-13 conversion: prepend 978 and recalculate check digit
            string isbn13 = "978" + isbn10.Substring(0, 9);

            int sum = 0;
            for (int i = 0; i < 12; i++)
            {
                int digit = isbn13[i] - '0';
                sum += (i % 2 == 0) ? digit : digit * 3;
            }

            int checkDigit = (10 - (sum % 10)) % 10;
            return isbn13 + checkDigit.ToString();
        }

        private async Task<(BookInfo, string)> GetBookInfoFromOllama(string text, string isbn, string metadataTitle, string metadataAuthor, CancellationToken token)
        {
            try
            {
                var prompt = $"""
                    Analyze the following book data to identify its title, author, edition, ISBN, and a specific category based on the rules below.

                    **Input Data:**
                    - ISBN hint from text: {isbn}
                    - Metadata title hint: "{metadataTitle}"
                    - Metadata author hint: "{metadataAuthor}"
                    - Text snippet: "{text.Substring(0, Math.Min(4000, text.Length))}"

                    **Instructions:**
                    Your response MUST be a single, raw JSON object with keys: "title", "title_confidence", "author", "category", "category_confidence", "edition", "isbn".

                    **Title Formatting Rules:**
                    - The "title" field must be only the book's actual title, with no author names unless they are truly part of the title (e.g., "Peter Norton's PC Bible" is valid, but "PC Bible by Peter Norton" is not).
                    - Remove any redundant words (e.g., "Fourth Edition Edition" should be "Fourth Edition").
                    - Remove any extraneous whitespace, double spaces, or trailing punctuation.
                    - The title should not contain any information other than the book's title.
                    - If you cannot determine a clear title, return "Unknown Title" with 0 confidence.

                    **Confidence Score Rules:**
                    - "title_confidence": An integer from 0-100 indicating your confidence in the identified title.
                    - "category_confidence": An integer from 0-100 indicating your confidence in the generated category.

                    **Category Generation Rules:**
                    CRITICAL: Ensure the category path is well-formatted with NO extra characters, underscores, or artifacts.
                    1. **Prioritize the book's title for categorization.** Use the `Metadata title hint` as the primary source to determine the category. Only use the `Text snippet` for context if the title is ambiguous or too generic.
                    2. Create a hierarchical category path using backslashes (\) ONLY as separators (e.g., Technology\Programming\Languages\Python).
                    3. The path must be 2-5 levels deep.
                    4. Each category level must be a proper, complete English word or phrase.
                    5. The path MUST start with one of the following MAIN CATEGORIES ONLY:
                       - Fiction
                       - Cooking & Food
                       - Gardening & Horticulture
                       - Homesteading & Self-Sufficiency
                       - Science
                       - Mathematics
                       - Technology
                       - Medicine & Health
                       - Business & Economics
                       - History
                       - Philosophy & Religion
                       - Psychology & Self-Help
                       - Arts & Crafts
                       - Literature & Language
                       - Education & Reference
                       - Travel & Geography
                       - Sports & Recreation
                       - Politics & Social Issues
                       - Biography & Memoir
                       - True Crime & Law
                       - Astronomy & Space
                       - Electronics & Engineering
                       - General Knowledge & Trivia
                    6. For Fiction, you can add an AGE RATING as the second level: Adult, Erotic, Young Adult, Teen, Children's, or General.
                    7. Be as specific as possible in subcategories.
                    8. Do NOT use underscores, special characters, or artifacts in category names.
                    9. Each level must be a complete, standalone term (no partial words or fragments).

                    **Category Examples:**
                    - A book titled "Advanced Python for Web Development" should be: Technology\Programming\Languages\Python\Web Development
                    - A book titled "The Tuscan Kitchen" should be: Cooking & Food\International Cuisine\Italian
                    - A book titled "A Galaxy of Stars" should be: Astronomy & Space\Observational Astronomy

                    **Final JSON Fields:**
                    - "title": The most accurate title (or "Unknown Title" if uncertain).
                    - "author": The primary author's name.
                    - "category": The generated category path with ONLY backslashes as separators.
                    - "edition": The book's edition, or an empty string if not found.
                    - "isbn": The most accurate ISBN found.
                    """;

                var requestData = new
                {
                    model = txtOllamaModel.Text,
                    prompt,
                    format = "json",
                    stream = false
                };

                var content = new StringContent(JsonSerializer.Serialize(requestData), Encoding.UTF8, "application/json");
                var requestUri = new Uri(new Uri(txtOllamaUrl.Text), "api/generate");
                var response = await _ollimaClient.PostAsync(requestUri, content, token);
                response.EnsureSuccessStatusCode();

                var responseBody = await response.Content.ReadAsStringAsync(token);
                var ollamaResponse = JsonSerializer.Deserialize<OllamaResponse>(responseBody);

                try
                {
                    var bookInfo = JsonSerializer.Deserialize<BookInfo>(ollamaResponse.response);
                    return (bookInfo, null);
                }
                catch (JsonException)
                {
                    return (null, "Failed: AI returned invalid JSON.");
                }
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException)
                {
                    Log($"Ollama request failed: {ex.Message}");
                    Debug.WriteLine($"Ollama request failed: {ex.Message}");
                }
                return (null, $"Failed: {ex.Message}");
            }
        }
        private async Task<OpenLibraryBook> GetBookInfoFromOpenLibraryAsync(string isbn, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(isbn) || isbn == "Not Found")
            {
                return null;
            }

            // Check the cache first.
            if (_isbnCache.TryGetValue(isbn, out var cachedBook))
            {
                return cachedBook;
            }

            try
            {
                string requestUri = $"api/books?bibkeys=ISBN:{isbn}&format=json&jscmd=data";
                
                // Get raw JSON response for debugging
                string rawJson = await _openLibraryClient.GetStringAsync(requestUri, token);
                
                // Log the raw JSON for debugging
                Debug.WriteLine($"=== Open Library API Response for ISBN {isbn} ===");
                Debug.WriteLine(rawJson);
                Debug.WriteLine($"=== End Response ===");
                
                Log($"DEBUG: Open Library response for {isbn}: {rawJson}");
                
                // Handle empty response
                if (string.IsNullOrWhiteSpace(rawJson) || rawJson == "{}" || rawJson == "null")
                {
                    Log($"Open Library: No book found for ISBN {isbn}");
                    return null;
                }
                
                // Deserialize using System.Text.Json with fully qualified name
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var response = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, OpenLibraryBook>>(rawJson, options);
                
                // Check if response is null or empty
                if (response == null || response.Count == 0)
                {
                    Log($"Open Library: Empty response for ISBN {isbn}");
                    return null;
                }
                
                var book = response.Values.FirstOrDefault();
                if (book != null)
                {
                    Log($"Open Library: Found book for ISBN {isbn}: {book.title}");
                    // Save the new result to the cache.
                    _isbnCache[isbn] = book;
                    SaveToIsbnCache(isbn, book);
                }
                else
                {
                    Log($"Open Library: ISBN {isbn} returned empty book entry");
                }
                return book;
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException)
                {
                    Log($"ISBN lookup failed for {isbn}: {ex.Message}");
                    Debug.WriteLine($"ISBN lookup failed for {isbn}: {ex.Message}");
                }
                return null;
            }
        }

        private void BtnApplyChanges_Click(object sender, EventArgs e)
        {
            // Step 1: Get the user-selected root directory from the TextBox.
            string baseDirectory = txtDirectory.Text;
            if (string.IsNullOrWhiteSpace(baseDirectory) || !Directory.Exists(baseDirectory))
            {
                Log("The base directory is not valid.");
                return;
            }

            toolStripStatusLabel1.Text = "Applying changes to files...";
            int successCount = 0;
            int failureCount = 0;
            var rowsToRemove = new List<DataRow>();

            foreach (DataRow row in bookDataTable.Rows)
            {
                if ((bool)row["Process"])
                {
                    try
                    {
                        string originalPath = row["OriginalFilePath"].ToString();
                        string newFileName = row["NewFileName"].ToString();
                        string newCategory = row["NewCategory"].ToString();

                        if (string.IsNullOrWhiteSpace(newFileName))
                        {
                            Log($"Skipping {Path.GetFileName(originalPath)} due to missing new name.");
                            failureCount++;
                            continue;
                        }

                        int.TryParse(row["TitleConfidence"].ToString().Replace("%", ""), out int titleConfidence);
                        int.TryParse(row["CategoryConfidence"].ToString().Replace("%", ""), out int categoryConfidence);

                        string destinationPath;
                        string logMessage;

                        // Decide action based on the feature flag and confidence scores.
                        if (_isCategoryMovingEnabled && (titleConfidence < 90 || categoryConfidence < 90))
                        {
                            // When moving is enabled, but confidence is low for either, rename in place.
                            string originalDir = Path.GetDirectoryName(originalPath);
                            destinationPath = Path.Combine(originalDir, newFileName);
                            logMessage = $"Renamed in place: {newFileName}";
                        }
                        else if (_isCategoryMovingEnabled)
                        {
                            // High confidence or manual override with moving enabled: Move and Rename.
                            string destinationDir = Path.Combine(baseDirectory, newCategory);
                            Directory.CreateDirectory(destinationDir);
                            destinationPath = Path.Combine(destinationDir, newFileName);
                            logMessage = $"Moved: {Path.GetFileName(originalPath)} -> {newCategory}\\{newFileName}";
                        }
                        else
                        {
                            // Moving is disabled: Always rename in place.
                            string originalDir = Path.GetDirectoryName(originalPath);
                            destinationPath = Path.Combine(originalDir, newFileName);
                            logMessage = $"Renamed in place: {newFileName}";
                        }

                        File.Move(originalPath, destinationPath);
                        Log(logMessage);
                        successCount++;
                        
                        // Add the new destination path to the processed files cache
                        AddToProcessedFilesCache(destinationPath);
                        
                        rowsToRemove.Add(row); // Mark row for removal on success.
                    }
                    catch (Exception ex)
                    {
                        Log($"Failed to move {row["OriginalFileName"]}: {ex.Message}");
                        failureCount++;
                    }
                }
            }

            // Remove successfully processed rows from the DataTable.
            foreach (var row in rowsToRemove)
            {
                bookDataTable.Rows.Remove(row);
            }

            // Clear all checkmarks on remaining books
            foreach (DataRow row in bookDataTable.Rows)
            {
                row["Process"] = false;
            }

            Log($"Finished applying changes. Success: {successCount}, Failed: {failureCount}.");
            toolStripStatusLabel1.Text = $"Changes applied: {successCount} successful, {failureCount} failed";

            // Final step: Clean up any empty directories that may have been left behind.
            if (_isCategoryMovingEnabled)
            {
                Log("Cleaning up empty directories...");
                CleanUpEmptyDirectories(baseDirectory);
                Log("Cleanup complete.");
            }
        }

        private string SanitizeFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return "Unnamed_File.pdf";

            // First, handle the extension separately to preserve it
            string name = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(ext)) ext = ".pdf";

            // Remove all invalid filename characters
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            // Replace periods in the filename (not extension) with underscores to avoid confusion
            name = name.Replace(".", "_");

            // Remove trailing/leading underscores and spaces
            name = name.Trim('_', ' ');

            // Collapse multiple consecutive underscores (using compiled regex)
            name = DuplicateUnderscoresRegex.Replace(name, "_");

            // Ensure we have a valid name
            if (string.IsNullOrWhiteSpace(name))
                name = "Unnamed_File";

            return name + ext;
        }

        /// <summary>
        /// Validates and cleans a category path from Ollama to ensure it's well-formed.
        /// Prevents malformed or corrupted category strings from breaking the filing system.
        /// </summary>
        private string ValidateCategoryPath(string rawCategory)
        {
            if (string.IsNullOrWhiteSpace(rawCategory))
                return "Uncategorized";

            // Normalize path separators (accept both \ and /)
            string path = rawCategory.Replace("/", "\\");

            // Remove any obviously corrupted parts (underscores at segment boundaries, fragments)
            // Split and validate each part
            var parts = path.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);

            var validParts = new List<string>();
            var validMainCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Fiction",
                "Cooking & Food",
                "Gardening & Horticulture",
                "Homesteading & Self-Sufficiency",
                "Science",
                "Mathematics",
                "Technology",
                "Medicine & Health",
                "Business & Economics",
                "History",
                "Philosophy & Religion",
                "Psychology & Self-Help",
                "Arts & Crafts",
                "Literature & Language",
                "Education & Reference",
                "Travel & Geography",
                "Sports & Recreation",
                "Politics & Social Issues",
                "Biography & Memoir",
                "True Crime & Law",
                "Astronomy & Space",
                "Electronics & Engineering",
                "General Knowledge & Trivia"
            };

            var fictionAgeRatings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Adult", "Erotic", "Young Adult", "Teen", "Children's", "General"
            };

            // Validate first part (must be a valid main category)
            if (parts.Length > 0)
            {
                string firstPart = parts[0].Trim();

                // Check if it's a valid main category
                if (validMainCategories.Contains(firstPart))
                {
                    validParts.Add(firstPart);

                    // If Fiction, validate age rating as second level
                    if (firstPart.Equals("Fiction", StringComparison.OrdinalIgnoreCase) && parts.Length > 1)
                    {
                        string secondPart = parts[1].Trim();
                        if (fictionAgeRatings.Contains(secondPart))
                        {
                            validParts.Add(secondPart);
                            // Add remaining parts (skip second part if it's an age rating)
                            for (int i = 2; i < parts.Length && validParts.Count < 5; i++)
                            {
                                string part = parts[i].Trim();
                                if (IsValidCategoryPart(part))
                                    validParts.Add(part);
                            }
                        }
                        else
                        {
                            // Age rating not valid, treat as subcategory
                            for (int i = 1; i < parts.Length && validParts.Count < 5; i++)
                            {
                                string part = parts[i].Trim();
                                if (IsValidCategoryPart(part))
                                    validParts.Add(part);
                            }
                        }
                    }
                    else
                    {
                        // Add remaining parts (limit to 5 levels total)
                        for (int i = 1; i < parts.Length && validParts.Count < 5; i++)
                        {
                            string part = parts[i].Trim();
                            if (IsValidCategoryPart(part))
                                validParts.Add(part);
                        }
                    }
                }
                else
                {
                    // First part is not a valid main category, return Uncategorized
                    return "Uncategorized";
                }
            }

            if (validParts.Count == 0)
                return "Uncategorized";

            return string.Join("\\", validParts);
        }

        /// <summary>
        /// Validates a single category path component.
        /// Ensures it's a proper word/phrase, not a fragment or artifact.
        /// </summary>
        private bool IsValidCategoryPart(string part)
        {
            if (string.IsNullOrWhiteSpace(part))
                return false;

            part = part.Trim();

            // Reject parts that are too short (likely fragments)
            if (part.Length < 2)
                return false;

            // Reject parts that are obviously corrupted (excessive underscores, special chars)
            if (Regex.IsMatch(part, @"^[_\-\.]+$"))
                return false;

            // Reject parts with leading/trailing underscores (corruption indicator)
            if (part.StartsWith("_") || part.EndsWith("_"))
                return false;

            // Reject all-numeric parts
            if (Regex.IsMatch(part, @"^\d+$"))
                return false;

            return true;
        }

        private string SanitizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "Uncategorized";

            // Validate and clean the category path
            path = path.Trim();

            // First pass: replace invalid path characters
            foreach (char c in Path.GetInvalidPathChars())
            {
                path = path.Replace(c, '_');
            }

            // Split by backslash and clean each component
            var parts = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            var cleanedParts = new List<string>();

            foreach (var part in parts)
            {
                var cleanPart = part.Trim();
                if (string.IsNullOrWhiteSpace(cleanPart)) continue;

                // Remove leading/trailing special characters and whitespace from each part
                cleanPart = Regex.Replace(cleanPart, @"^[\s\-_\.]+|[\s\-_\.]+$", "");

                // Replace multiple consecutive underscores with single underscore (compiled regex)
                cleanPart = DuplicateUnderscoresRegex.Replace(cleanPart, "_");

                // Collapse multiple spaces (compiled regex)
                cleanPart = DoubleSpaceRegex.Replace(cleanPart, " ");

                if (!string.IsNullOrWhiteSpace(cleanPart))
                {
                    // Ensure part is not too long (Windows path limit considerations)
                    if (cleanPart.Length > 100)
                        cleanPart = cleanPart.Substring(0, 100).TrimEnd();

                    cleanedParts.Add(cleanPart);
                }
            }

            // Validate the final path is reasonable (2-5 levels deep as per prompt)
            if (cleanedParts.Count == 0)
                return "Uncategorized";

            if (cleanedParts.Count > 5)
                cleanedParts = cleanedParts.Take(5).ToList();

            var finalPath = string.Join("\\", cleanedParts);

            // Final validation: ensure path doesn't start with invalid characters
            while (finalPath.Length > 0 && (finalPath[0] == '\\' || finalPath[0] == ' ' || finalPath[0] == '_'))
                finalPath = finalPath.Substring(1);

            return string.IsNullOrWhiteSpace(finalPath) ? "Uncategorized" : finalPath;
        }
        private string CleanBookTitle(string rawTitle, string author)
        {
            if (string.IsNullOrWhiteSpace(rawTitle))
                return "Untitled";

            // Convert to lowercase for consistent processing.
            var title = rawTitle.ToLower();

            // Remove redundant "edition edition" or similar
            title = Regex.Replace(title, @"\b(edition)\s+\1\b", "$1", RegexOptions.IgnoreCase);

            // Remove trailing "by {author}" if present and not part of the actual title
            if (!string.IsNullOrWhiteSpace(author))
            {
                // Remove "by Author" at the end, but not if author is part of the title
                var byAuthorPattern = $@"\bby\s+{Regex.Escape(author.ToLower())}\b";
                if (Regex.IsMatch(title, byAuthorPattern, RegexOptions.IgnoreCase))
                {
                    title = Regex.Replace(title, byAuthorPattern, "", RegexOptions.IgnoreCase).Trim();
                }
            }

            // Remove double spaces and trim (using compiled regex for performance)
            title = DoubleSpaceRegex.Replace(title, " ").Trim();

            // Remove extraneous punctuation at the end (using compiled regex)
            title = TrailingPunctuationRegex.Replace(title, "");

            // Convert to proper title case.
            TextInfo textInfo = CultureInfo.CurrentCulture.TextInfo;
            title = textInfo.ToTitleCase(title);

            return title;
        }

        /// <summary>
        /// Simple CSV parser that handles quoted fields and escaped quotes
        /// </summary>
        private string[] ParseCsvLine(string line)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        // Escaped quote - add one quote to current field
                        current.Append('"');
                        i++; // Skip the next quote
                    }
                    else
                    {
                        // Toggle quote mode
                        inQuotes = !inQuotes;
                    }
                }
                else if (c == ',' && !inQuotes)
                {
                    // Field separator outside quotes
                    result.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
            
            // Add the last field
            result.Add(current.ToString());
            
            return result.ToArray();
        }
        /// <summary>
        /// Converts Open Library subjects into a hierarchical category path.
        /// Examples:
        /// - "Python (Computer program language)" → "Technology\Programming\Languages\Python"
        /// - "Science fiction" → "Fiction\Science Fiction"
        /// - "Web development" → "Technology\Web Development"
        /// </summary>
        private string ConvertOpenLibrarySubjectsToCategory(List<string> subjects)
        {
            if (subjects == null || subjects.Count == 0)
                return null;

            // Try to find programming language first (most specific)
            foreach (var subject in subjects)
            {
                var programCategory = MapProgrammingLanguage(subject);
                if (!string.IsNullOrEmpty(programCategory))
                    return programCategory;
            }

            // Try to find other specific categories
            foreach (var subject in subjects)
            {
                var category = MapGeneralSubject(subject);
                if (!string.IsNullOrEmpty(category))
                    return category;
            }

            // If no specific match found, try broader categorization
            foreach (var subject in subjects)
            {
                var broadCategory = MapBroadCategory(subject);
                if (!string.IsNullOrEmpty(broadCategory))
                    return broadCategory;
            }

            return null;  // No suitable category found
        }

        /// <summary>
        /// Maps programming languages and related subjects to proper categories.
        /// </summary>
        private string MapProgrammingLanguage(string subject)
        {
            var subjectLower = subject.ToLower();

            // Programming Languages
            if (subjectLower.Contains("python") || subjectLower.Contains("python ("))
                return "Technology\\Programming\\Languages\\Python";
            if (subjectLower.Contains("c#") || subjectLower.Contains("csharp") || subjectLower.Contains("c sharp"))
                return "Technology\\Programming\\Languages\\CSharp";
            if (subjectLower.Contains("java") && !subjectLower.Contains("javascript"))
                return "Technology\\Programming\\Languages\\Java";
            if (subjectLower.Contains("javascript") || subjectLower.Contains("js ("))
                return "Technology\\Programming\\Languages\\JavaScript";
            if (subjectLower.Contains("c++") || subjectLower.Contains("cpp") || subjectLower.Contains("c plus"))
                return "Technology\\Programming\\Languages\\Cpp";
            if (subjectLower.Contains("c (") || (subjectLower.Contains(" c ") && subjectLower.Contains("programming")))
                return "Technology\\Programming\\Languages\\C";
            if (subjectLower.Contains("rust"))
                return "Technology\\Programming\\Languages\\Rust";
            if (subjectLower.Contains("go (") || subjectLower.Contains("golang"))
                return "Technology\\Programming\\Languages\\Go";
            if (subjectLower.Contains("ruby"))
                return "Technology\\Programming\\Languages\\Ruby";
            if (subjectLower.Contains("php"))
                return "Technology\\Programming\\Languages\\Php";
            if (subjectLower.Contains("swift"))
                return "Technology\\Programming\\Languages\\Swift";
            if (subjectLower.Contains("kotlin"))
                return "Technology\\Programming\\Languages\\Kotlin";
            if (subjectLower.Contains("typescript"))
                return "Technology\\Programming\\Languages\\Typescript";
            if (subjectLower.Contains("r (") || (subjectLower.Contains(" r ") && subjectLower.Contains("programming")))
                return "Technology\\Programming\\Languages\\R";
            if (subjectLower.Contains("sql"))
                return "Technology\\Databases\\SQL";

            // Development & Web
            if (subjectLower.Contains("web development") || subjectLower.Contains("web application"))
                return "Technology\\Web Development";
            if (subjectLower.Contains("mobile") && (subjectLower.Contains("development") || subjectLower.Contains("app")))
                return "Technology\\Mobile Development";
            if (subjectLower.Contains("artificial intelligence") || subjectLower.Contains("machine learning") || subjectLower.Contains("ai"))
                return "Technology\\Artificial Intelligence";
            if (subjectLower.Contains("data science") || subjectLower.Contains("big data"))
                return "Technology\\Data Science";
            if (subjectLower.Contains("software development") || subjectLower.Contains("software engineering"))
                return "Technology\\Software Development";
            if (subjectLower.Contains("game development") || subjectLower.Contains("game design"))
                return "Technology\\Game Development";
            if (subjectLower.Contains("database") && !subjectLower.Contains("sql"))
                return "Technology\\Databases";
            if (subjectLower.Contains("security") && (subjectLower.Contains("cyber") || subjectLower.Contains("computer")))
                return "Technology\\Security";

            return null;
        }

        /// <summary>
        /// Maps other specific subjects to categories.
        /// </summary>
        private string MapGeneralSubject(string subject)
        {
            var subjectLower = subject.ToLower();

            // Fiction genres
            if (subjectLower.Contains("science fiction"))
                return "Fiction\\Science Fiction";
            if (subjectLower.Contains("fantasy"))
                return "Fiction\\Fantasy";
            if (subjectLower.Contains("mystery") || subjectLower.Contains("detective"))
                return "Fiction\\Mystery";
            if (subjectLower.Contains("romance"))
                return "Fiction\\Romance";
            if (subjectLower.Contains("horror") || subjectLower.Contains("scary"))
                return "Fiction\\Horror";
            if (subjectLower.Contains("thriller") || subjectLower.Contains("suspense"))
                return "Fiction\\Thriller";
            if (subjectLower.Contains("historical fiction"))
                return "Fiction\\Historical";

            // Non-Fiction
            if (subjectLower.Contains("business"))
                return "Business & Economics";
            if (subjectLower.Contains("history"))
                return "History";
            if (subjectLower.Contains("biography") || subjectLower.Contains("memoir"))
                return "Biography & Memoir";
            if (subjectLower.Contains("cooking") || subjectLower.Contains("recipes") || subjectLower.Contains("food"))
                return "Cooking & Food";
            if (subjectLower.Contains("science") && !subjectLower.Contains("science fiction") && !subjectLower.Contains("computer"))
                return "Science";
            if (subjectLower.Contains("math") || subjectLower.Contains("mathematics"))
                return "Mathematics";
            if (subjectLower.Contains("psychology") || subjectLower.Contains("self-help"))
                return "Psychology & Self-Help";
            if (subjectLower.Contains("health") || subjectLower.Contains("medicine") || subjectLower.Contains("medical"))
                return "Medicine & Health";
            if (subjectLower.Contains("art") || subjectLower.Contains("design") || subjectLower.Contains("craft"))
                return "Arts & Crafts";
            if (subjectLower.Contains("music"))
                return "Arts & Crafts\\Music";
            if (subjectLower.Contains("sports") || subjectLower.Contains("recreation"))
                return "Sports & Recreation";
            if (subjectLower.Contains("travel") || subjectLower.Contains("geography"))
                return "Travel & Geography";
            if (subjectLower.Contains("gardening") || subjectLower.Contains("horticulture"))
                return "Gardening & Horticulture";
            if (subjectLower.Contains("philosophy") || subjectLower.Contains("religion"))
                return "Philosophy & Religion";

            return null;
        }

        /// <summary>
        /// Maps very broad subjects to main categories.
        /// </summary>
        private string MapBroadCategory(string subject)
        {
            var subjectLower = subject.ToLower().Trim();

            // Very broad categories
            if (subjectLower == "fiction")
                return "Fiction\\General";
            if (subjectLower == "nonfiction" || subjectLower == "non-fiction")
                return "General Knowledge & Trivia";
            if (subjectLower.Contains("computer") || subjectLower.Contains("programming") || subjectLower.Contains("software"))
                return "Technology";
            if (subjectLower.Contains("business"))
                return "Business & Economics";
            if (subjectLower.Contains("literature") || subjectLower.Contains("language"))
                return "Literature & Language";
            if (subjectLower.Contains("education") || subjectLower.Contains("reference"))
                return "Education & Reference";

            return null;
        }

        private bool IsBlockedTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;

            var norm = title.Trim().ToLowerInvariant();
            var normNoSpaces = Regex.Replace(norm, @"\s+", "");

            // Block titles that are too short or generic
            if (norm.Length < 3) return true;
            if (normNoSpaces.Length < 3) return true;

            // Block titles from built-in list
            var blockedTitles = new[] {
                "ophthalmicanaesthesia",  // Known junk title
                "error",
                "unknown",
                "untitled",
                "no title",
                "notfound",
                "n/a",
                "none",
                "page"
            };

            if (blockedTitles.Contains(normNoSpaces))
                return true;

            // Block titles from custom list (loaded from blocked_titles.txt)
            if (_customBlockedTitles.Contains(normNoSpaces))
                return true;

            // Block titles that are purely numeric using compiled regex
            if (NumericOnlyRegex.IsMatch(normNoSpaces))
                return true;

            // Block titles that are obviously metadata (using compiled regex)
            if (MetadataPageRegex.IsMatch(norm))
                return true;

            return false;
        }
    }

    // Helper classes for JSON deserialization
    public class BookInfo
    {
        public string title { get; set; }
        public int title_confidence { get; set; }
        public string author { get; set; }
        public string category { get; set; }
        public int category_confidence { get; set; }
        public string edition { get; set; }
        public string isbn { get; set; }
    }

    public class OllamaResponse
    {
        public string response { get; set; }
    }

    // Helper classes for Open Library API
    public class OpenLibraryBook
    {
        public string title { get; set; }
        public List<OpenLibraryAuthor> authors { get; set; }
        public List<string> subjects { get; set; }  // NEW: Subjects from Open Library
    }

    public class OpenLibraryAuthor
    {
        public string name { get; set; }
    }
}