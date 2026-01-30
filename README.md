# eBookOrganizer

A Windows Forms desktop application for intelligent batch processing of PDF books. eBookOrganizer combines local AI analysis with the Open Library API to automatically extract metadata, organize books, and rename files intelligently.

![.NET 9.0](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet) ![Windows](https://img.shields.io/badge/Platform-Windows%20Forms-0078D4) ![License](https://img.shields.io/badge/License-MIT-green)

## Features

- **Batch PDF Processing**: Process multiple PDF files concurrently with intelligent throttling
- **AI-Powered Analysis**: Uses Ollama (local LLM) to extract title, author, category, and ISBN from PDF content
- **ISBN Verification**: Validates AI results against the Open Library API for accuracy
- **Smart Caching**: Multi-layer caching system reduces redundant API calls and PDF re-processing
- **PDF Cover Preview**: Extract and display thumbnail cover images with hover enlargement
- **Intelligent Renaming**: Automatically renames files based on metadata while avoiding false positives
- **Category Organization**: Validates and sanitizes book categories for safe file organization
- **Real-time UI Updates**: Live status tracking for each file during batch processing
- **Processed File Tracking**: Remembers processed files across application restarts
- **Cancelable Operations**: Gracefully cancel batch processing at any time

## System Requirements

- **OS**: Windows 10 or later
- **.NET Runtime**: .NET 9.0 or later (can be installed from [dotnet.microsoft.com](https://dotnet.microsoft.com))
- **Ollama** (optional): For AI-powered book analysis
  - Download from [ollama.ai](https://ollama.ai)
  - Ensure Ollama is running before processing books
  - Compatible with various models: Llama 2, Mistral, Neural Chat, etc.

## Installation

### From Source

1. Clone the repository:
   ```bash
   git clone https://github.com/yourusername/eBookOrganizer.git
   cd eBookOrganizer
   ```

2. Build the project:
   ```bash
   dotnet build -c Release
   ```

3. Run the application:
   ```bash
   dotnet run
   ```

### As Executable

1. Build as self-contained executable:
   ```bash
   dotnet publish -c Release -r win-x64 --self-contained
   ```

2. Find the executable in `bin/Release/net9.0-windows/win-x64/publish/eBookOrganizer.exe`

## Usage

### Basic Workflow

1. **Launch the Application**
   - Run eBookOrganizer.exe

2. **Select Directory**
   - Click "Select Directory" to choose a folder containing PDF files
   - The application recursively scans subdirectories for `.pdf` files
   - Files are displayed in the grid with real-time status updates

3. **Review and Configure**
   - Examine the list of files to process
   - Uncheck any files you don't want to process
   - Rows with blocked/junk titles are automatically unchecked
   - Hover over cover thumbnails to preview book covers

4. **Process Books**
   - Click "Process Books" to start batch analysis
   - The application processes up to 4 files concurrently by default
   - Status updates show: "Extracting text" → "Analyzing with AI" → "Verifying with ISBN lookup"

5. **Review Results**
   - **Title**: AI-extracted book title with confidence score
   - **IsbnTitle**: Title from Open Library (if ISBN found)
   - **Author**: AI-extracted or Open Library verified author
   - **Category**: AI-categorized subject matter (or "Uncategorized")
   - **ISBN**: Extracted or verified ISBN
   - **Process**: Checkbox to approve/deny individual file processing

6. **Apply Changes**
   - Click "Apply Changes" to rename/move selected files
   - Files are renamed to: `[Title] - [Edition] - [ISBN]`
   - Files are moved to category subdirectories (if enabled)

### Caching System

The application maintains three caches to improve efficiency:

- **ISBN Cache** (`isbn_cache.csv`): ISBN → Open Library book data
- **AI Cache** (`ai_cache.csv`): File path → AI analysis results
- **Processed Files Cache** (`processed_files_cache.txt`): Tracked processed files

**Clear AI Cache**: Click "Clear AI Cache" to force re-analysis of previously cached files

## Configuration

### Ollama Setup (Required for AI Analysis)

1. **Install Ollama**: Download from [ollama.ai](https://ollama.ai)

2. **Pull a Model**:
   ```bash
   ollama pull mistral
   ```
   Available models: llama2, mistral, neural-chat, dolphin-mixtral, etc.

3. **Start Ollama Service**:
   ```bash
   ollama serve
   ```
   Ollama will run on `http://localhost:11434` by default

4. **Verify Connection**: BookEditor will attempt to connect when you click "Process Books"

### Feature Flags

Key configurable options in `Form1.cs`:

```csharp
private static readonly int CONCURRENT_PROCESSING = 4;  // Max concurrent file processing
private static readonly TimeSpan OLLAMA_TIMEOUT = TimeSpan.FromMinutes(10);  // AI analysis timeout
private static readonly TimeSpan OPEN_LIBRARY_TIMEOUT = TimeSpan.FromMinutes(5);  // API timeout
```

## Architecture

### Data Flow

```
Directory Scan
    ↓
[DataGridView] displays file list
    ↓
User Selection & Configuration
    ↓
Text Extraction (PdfPig)
    ↓
AI Analysis (Ollama) + Cover Image Extraction
    ↓
ISBN Verification (Open Library API)
    ↓
Metadata Matching & Validation
    ↓
File Renaming/Organization
```

### Key Classes

- **Form1**: Main UI form and orchestrator for all operations
- **BookInfo**: Contains AI-analyzed metadata (title, author, category, ISBN, confidence scores)
- **OpenLibraryBook**: Deserialized Open Library API response
- **OllamaResponse**: Wrapper for Ollama API responses

### Threading Model

- **Concurrent Processing**: Up to 4 PDFs processed in parallel via `Parallel.ForEachAsync`
- **Semaphore Throttling**: `_throttler` limits concurrent tasks
- **PDF Reading Lock**: `_pdfReadingSemaphore` ensures 1 PDF read at a time (library limitation)
- **CSV Write Lock**: `_csvWriteSemaphore` serializes cache file writes
- **Thread-Safe Counters**: Uses `Interlocked` operations for statistics

## API Integrations

### Open Library API

- **Endpoint**: `https://openlibrary.org/`
- **Rate Limiting**: No strict limits for basic lookups
- **Usage**: ISBN-based book lookups to verify AI results
- **Caching**: Results cached in `isbn_cache.csv` to minimize requests

### Ollama (Local LLM)

- **Endpoint**: `http://localhost:11434` (local, no external calls)
- **Model**: Configurable (defaults to available local model)
- **Prompt**: Instructs AI to extract title, author, category, ISBN with confidence scores
- **Timeout**: 10 minutes per request

## Troubleshooting

### Issue: "Failed: Network error" or Ollama connection errors
- **Solution**: Verify Ollama is running (`ollama serve`)
- Check firewall settings allowing local connections
- Ensure Ollama model is installed (`ollama pull mistral`)

### Issue: PDF text extraction fails
- **Solution**: Some PDFs are image-only (scanned documents)
- These cannot be processed without OCR (not currently supported)
- Check PDF file integrity and format

### Issue: Cover image shows red X
- **Solution**: PDF has no embedded images or images couldn't be extracted
- This is normal for PDFs without embedded covers
- Processing will continue normally; file renaming based on text extraction

### Issue: "Junk title detected" - row unchecked
- **Solution**: AI returned a poor quality title (too short, generic, error text)
- Manually check the row to process anyway, or leave unchecked to skip

### Issue: File processing is slow
- **Solution**: Reduce concurrent processing in code (default is 4)
- Close other applications to free memory
- Reduce Ollama model complexity if using large models

## Performance Considerations

- **PDF I/O**: Limited to 1 concurrent read via semaphore (library constraint)
- **AI Analysis**: Dominates processing time; model complexity affects speed
- **Network**: Open Library API calls are relatively fast
- **Memory**: Cover image caching uses memory; safe for typical workflows (100s of books)

## File Organization

```
eBookOrganizer/
├── bin/                          # Build output (not in repo)
├── obj/                          # Build artifacts (not in repo)
├── Form1.cs                       # Main application logic (~2700 lines)
├── Form1.Designer.cs              # Auto-generated UI definitions
├── Form1.resx                     # UI resource file
├── Program.cs                     # Entry point
├── eBookOrganizer.csproj          # Project configuration
└── README.md                      # This file
```

### Generated Files (User Data)

When run, the application creates:
- `isbn_cache.csv` - Cached ISBN lookups
- `ai_cache.csv` - Cached AI analysis results
- `processed_files_cache.txt` - List of processed files

These are excluded from version control and can be safely deleted.

## Contributing

Contributions are welcome! Please follow these guidelines:

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/YourFeature`)
3. Commit changes with clear messages
4. Push to your fork and create a Pull Request
5. Ensure the application builds without errors
6. Test with sample PDF files

## Known Limitations

- **Single-file Architecture**: Most logic is in Form1.cs (large file but straightforward)
- **No Unit Tests**: Testing is manual; automated test suite would be valuable
- **UI Thread Operations**: DataGridView updates block on UI thread
- **Hardcoded Ollama Endpoint**: Currently uses `localhost:11434`; no configuration UI
- **No Undo**: Applied changes cannot be reversed; consider backing up files first
- **No OCR**: Cannot process image-only PDFs
- **Category-Based Filing**: Disabled by default; can be enabled by modifying `_isCategoryMovingEnabled`

## Future Enhancements

- [ ] Unit and integration tests
- [ ] Configurable Ollama endpoint via UI
- [ ] OCR support for scanned PDFs
- [ ] Progress persistence (resume interrupted processing)
- [ ] Dewey Decimal / Library of Congress categorization
- [ ] Undo functionality
- [ ] Multi-language support
- [ ] Drag-and-drop file/folder selection

## License

This project is licensed under the MIT License - see the LICENSE file for details.

## Support

For issues, questions, or suggestions:
- Open an issue on GitHub
- Check existing issues and discussions for solutions
- Provide PDF samples when reporting PDF-specific issues

## Acknowledgments

- [PdfPig](https://github.com/UglyToad/PdfPig) - PDF reading and text extraction
- [Ollama](https://ollama.ai) - Local AI model running
- [Open Library API](https://openlibrary.org) - ISBN lookup and verification
- [PDFsharp](https://www.pdfsharp.net/) - PDF manipulation capabilities
- [Newtonsoft.Json](https://www.newtonsoft.com/json) - JSON deserialization

---

**Last Updated**: 2026-01-29  
**Current Version**: 1.0  
**.NET Target**: net9.0-windows
