namespace eBookOrganizer
{
    partial class Form1
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (components != null)
                {
                    components.Dispose();
                }
                _statsUpdateTimer?.Dispose();
                _csvWriteSemaphore?.Dispose();
                _throttler?.Dispose();
                _pdfReadingSemaphore?.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.btnSelectDirectory = new System.Windows.Forms.Button();
            this.txtDirectory = new System.Windows.Forms.TextBox();
            this.folderBrowserDialog1 = new System.Windows.Forms.FolderBrowserDialog();
            this.dataGridView1 = new System.Windows.Forms.DataGridView();
            this.btnProcessBooks = new System.Windows.Forms.Button();
            this.btnApplyChanges = new System.Windows.Forms.Button();
            this.logTextBox = new System.Windows.Forms.TextBox();
            this.progressBar1 = new System.Windows.Forms.ProgressBar();
            this.btnCancel = new System.Windows.Forms.Button();
            this.txtOllamaUrl = new System.Windows.Forms.TextBox();
            this.txtOllamaModel = new System.Windows.Forms.TextBox();
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.btnClearAiCache = new System.Windows.Forms.Button();
            this.statsFlowLayoutPanel = new System.Windows.Forms.FlowLayoutPanel();
            this.lblErrorCount = new System.Windows.Forms.Label();
            this.lblFailedCount = new System.Windows.Forms.Label();
            this.lblCorrectCount = new System.Windows.Forms.Label();
            this.lblProgressStats = new System.Windows.Forms.Label();
            this.statusStrip1 = new System.Windows.Forms.StatusStrip();
            this.toolStripStatusLabel1 = new System.Windows.Forms.ToolStripStatusLabel();
            this.chkEnableCategoryMoving = new System.Windows.Forms.CheckBox();
            this.chkSkipStrictNameFiltering = new System.Windows.Forms.CheckBox();
            this.btnReloadBlockedTitles = new System.Windows.Forms.Button();
            this.btnOpenBlockedTitlesFile = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.dataGridView1)).BeginInit();
            this.statsFlowLayoutPanel.SuspendLayout();
            this.statusStrip1.SuspendLayout();
            this.SuspendLayout();
            // 
            // btnSelectDirectory
            // 
            this.btnSelectDirectory.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnSelectDirectory.Location = new System.Drawing.Point(1399, 12);
            this.btnSelectDirectory.Name = "btnSelectDirectory";
            this.btnSelectDirectory.Size = new System.Drawing.Size(94, 29);
            this.btnSelectDirectory.TabIndex = 0;
            this.btnSelectDirectory.Text = "Select Dir";
            this.btnSelectDirectory.UseVisualStyleBackColor = true;
            // 
            // txtDirectory
            // 
            this.txtDirectory.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtDirectory.Location = new System.Drawing.Point(12, 12);
            this.txtDirectory.Name = "txtDirectory";
            this.txtDirectory.Size = new System.Drawing.Size(1381, 27);
            this.txtDirectory.TabIndex = 1;
            // 
            // dataGridView1
            // 
            this.dataGridView1.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) 
            | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.dataGridView1.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.dataGridView1.Location = new System.Drawing.Point(12, 118);
            this.dataGridView1.Name = "dataGridView1";
            this.dataGridView1.RowHeadersWidth = 51;
            this.dataGridView1.RowTemplate.Height = 29;
            this.dataGridView1.Size = new System.Drawing.Size(1481, 497);
            this.dataGridView1.TabIndex = 2;
            // 
            // btnProcessBooks
            // 
            this.btnProcessBooks.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnProcessBooks.Location = new System.Drawing.Point(12, 621);
            this.btnProcessBooks.Name = "btnProcessBooks";
            this.btnProcessBooks.Size = new System.Drawing.Size(131, 29);
            this.btnProcessBooks.TabIndex = 3;
            this.btnProcessBooks.Text = "Process Books";
            this.btnProcessBooks.UseVisualStyleBackColor = true;
            // 
            // btnApplyChanges
            // 
            this.btnApplyChanges.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnApplyChanges.Location = new System.Drawing.Point(149, 621);
            this.btnApplyChanges.Name = "btnApplyChanges";
            this.btnApplyChanges.Size = new System.Drawing.Size(131, 29);
            this.btnApplyChanges.TabIndex = 4;
            this.btnApplyChanges.Text = "Apply Changes";
            this.btnApplyChanges.UseVisualStyleBackColor = true;
            // 
            // logTextBox
            // 
            this.logTextBox.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.logTextBox.Location = new System.Drawing.Point(12, 656);
            this.logTextBox.Multiline = true;
            this.logTextBox.Name = "logTextBox";
            this.logTextBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.logTextBox.Size = new System.Drawing.Size(1481, 175);
            this.logTextBox.TabIndex = 5;
            // 
            // progressBar1
            // 
            this.progressBar1.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar1.Location = new System.Drawing.Point(423, 621);
            this.progressBar1.Name = "progressBar1";
            this.progressBar1.Size = new System.Drawing.Size(1070, 29);
            this.progressBar1.TabIndex = 6;
            // 
            // btnCancel
            // 
            this.btnCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.btnCancel.Location = new System.Drawing.Point(286, 621);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(131, 29);
            this.btnCancel.TabIndex = 7;
            this.btnCancel.Text = "Cancel";
            this.btnCancel.UseVisualStyleBackColor = true;
            // 
            // txtOllamaUrl
            // 
            this.txtOllamaUrl.Location = new System.Drawing.Point(114, 47);
            this.txtOllamaUrl.Name = "txtOllamaUrl";
            this.txtOllamaUrl.Size = new System.Drawing.Size(262, 27);
            this.txtOllamaUrl.TabIndex = 8;
            this.txtOllamaUrl.Text = "http://localhost:11434";
            // 
            // txtOllamaModel
            // 
            this.txtOllamaModel.Location = new System.Drawing.Point(114, 80);
            this.txtOllamaModel.Name = "txtOllamaModel";
            this.txtOllamaModel.Size = new System.Drawing.Size(262, 27);
            this.txtOllamaModel.TabIndex = 9;
            this.txtOllamaModel.Text = "llama3.2";
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(12, 50);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(96, 20);
            this.label1.TabIndex = 10;
            this.label1.Text = "Ollama URL:";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(12, 83);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(101, 20);
            this.label2.TabIndex = 11;
            this.label2.Text = "Ollama Model:";
            // 
            // btnClearAiCache
            // 
            this.btnClearAiCache.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnClearAiCache.Location = new System.Drawing.Point(1348, 83);
            this.btnClearAiCache.Name = "btnClearAiCache";
            this.btnClearAiCache.Size = new System.Drawing.Size(145, 29);
            this.btnClearAiCache.TabIndex = 12;
            this.btnClearAiCache.Text = "Clear AI Cache";
            this.btnClearAiCache.UseVisualStyleBackColor = true;
            //
            // chkEnableCategoryMoving
            //
            this.chkEnableCategoryMoving.AutoSize = true;
            this.chkEnableCategoryMoving.Location = new System.Drawing.Point(400, 50);
            this.chkEnableCategoryMoving.Name = "chkEnableCategoryMoving";
            this.chkEnableCategoryMoving.Size = new System.Drawing.Size(180, 24);
            this.chkEnableCategoryMoving.TabIndex = 13;
            this.chkEnableCategoryMoving.Text = "Enable Category Moving";
            this.chkEnableCategoryMoving.UseVisualStyleBackColor = true;
            this.chkEnableCategoryMoving.CheckedChanged += new System.EventHandler(this.ChkEnableCategoryMoving_CheckedChanged);
            //
            // chkSkipStrictNameFiltering
            //
            this.chkSkipStrictNameFiltering.AutoSize = true;
            this.chkSkipStrictNameFiltering.Location = new System.Drawing.Point(400, 80);
            this.chkSkipStrictNameFiltering.Name = "chkSkipStrictNameFiltering";
            this.chkSkipStrictNameFiltering.Size = new System.Drawing.Size(190, 24);
            this.chkSkipStrictNameFiltering.TabIndex = 13;
            this.chkSkipStrictNameFiltering.Text = "Skip Strict Name Filtering";
            this.chkSkipStrictNameFiltering.UseVisualStyleBackColor = true;
            this.chkSkipStrictNameFiltering.CheckedChanged += new System.EventHandler(this.ChkSkipStrictNameFiltering_CheckedChanged);
            //
            // btnReloadBlockedTitles
            //
            this.btnReloadBlockedTitles.Location = new System.Drawing.Point(670, 47);
            this.btnReloadBlockedTitles.Name = "btnReloadBlockedTitles";
            this.btnReloadBlockedTitles.Size = new System.Drawing.Size(150, 29);
            this.btnReloadBlockedTitles.TabIndex = 14;
            this.btnReloadBlockedTitles.Text = "Reload Blocked Titles";
            this.btnReloadBlockedTitles.UseVisualStyleBackColor = true;
            this.btnReloadBlockedTitles.Click += new System.EventHandler(this.BtnReloadBlockedTitles_Click);
            //
            // btnOpenBlockedTitlesFile
            //
            this.btnOpenBlockedTitlesFile.Location = new System.Drawing.Point(830, 47);
            this.btnOpenBlockedTitlesFile.Name = "btnOpenBlockedTitlesFile";
            this.btnOpenBlockedTitlesFile.Size = new System.Drawing.Size(150, 29);
            this.btnOpenBlockedTitlesFile.TabIndex = 15;
            this.btnOpenBlockedTitlesFile.Text = "Edit Blocked Titles";
            this.btnOpenBlockedTitlesFile.UseVisualStyleBackColor = true;
            this.btnOpenBlockedTitlesFile.Click += new System.EventHandler(this.BtnOpenBlockedTitlesFile_Click);
            //
            // statsFlowLayoutPanel
            // 
            this.statsFlowLayoutPanel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.statsFlowLayoutPanel.AutoSize = true;
            this.statsFlowLayoutPanel.Controls.Add(this.lblErrorCount);
            this.statsFlowLayoutPanel.Controls.Add(this.lblFailedCount);
            this.statsFlowLayoutPanel.Controls.Add(this.lblCorrectCount);
            this.statsFlowLayoutPanel.Controls.Add(this.lblProgressStats);
            this.statsFlowLayoutPanel.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
            this.statsFlowLayoutPanel.Location = new System.Drawing.Point(1087, 621);
            this.statsFlowLayoutPanel.Name = "statsFlowLayoutPanel";
            this.statsFlowLayoutPanel.Size = new System.Drawing.Size(406, 29);
            this.statsFlowLayoutPanel.TabIndex = 13;
            // 
            // lblErrorCount
            // 
            this.lblErrorCount.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblErrorCount.AutoSize = true;
            this.lblErrorCount.Location = new System.Drawing.Point(345, 0);
            this.lblErrorCount.Name = "lblErrorCount";
            this.lblErrorCount.Padding = new System.Windows.Forms.Padding(5, 5, 0, 0);
            this.lblErrorCount.Size = new System.Drawing.Size(58, 25);
            this.lblErrorCount.TabIndex = 16;
            this.lblErrorCount.Text = "Errors: 0";
            // 
            // lblFailedCount
            // 
            this.lblFailedCount.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblFailedCount.AutoSize = true;
            this.lblFailedCount.Location = new System.Drawing.Point(271, 0);
            this.lblFailedCount.Name = "lblFailedCount";
            this.lblFailedCount.Padding = new System.Windows.Forms.Padding(5, 5, 0, 0);
            this.lblFailedCount.Size = new System.Drawing.Size(68, 25);
            this.lblFailedCount.TabIndex = 15;
            this.lblFailedCount.Text = "Failed: 0";
            // 
            // lblCorrectCount
            // 
            this.lblCorrectCount.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblCorrectCount.AutoSize = true;
            this.lblCorrectCount.Location = new System.Drawing.Point(186, 0);
            this.lblCorrectCount.Name = "lblCorrectCount";
            this.lblCorrectCount.Padding = new System.Windows.Forms.Padding(5, 5, 0, 0);
            this.lblCorrectCount.Size = new System.Drawing.Size(79, 25);
            this.lblCorrectCount.TabIndex = 14;
            this.lblCorrectCount.Text = "Skipped: 0";
            // 
            // lblProgressStats
            // 
            this.lblProgressStats.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblProgressStats.AutoSize = true;
            this.lblProgressStats.Location = new System.Drawing.Point(91, 0);
            this.lblProgressStats.Name = "lblProgressStats";
            this.lblProgressStats.Padding = new System.Windows.Forms.Padding(5, 5, 0, 0);
            this.lblProgressStats.Size = new System.Drawing.Size(89, 25);
            this.lblProgressStats.TabIndex = 13;
            this.lblProgressStats.Text = "Progress: 0/0";
            // 
            // statusStrip1
            // 
            this.statusStrip1.ImageScalingSize = new System.Drawing.Size(20, 20);
            this.statusStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.toolStripStatusLabel1});
            this.statusStrip1.Location = new System.Drawing.Point(0, 839);
            this.statusStrip1.Name = "statusStrip1";
            this.statusStrip1.Size = new System.Drawing.Size(1505, 30);
            this.statusStrip1.TabIndex = 17;
            this.statusStrip1.Text = "statusStrip1";
            // 
            // toolStripStatusLabel1
            // 
            this.toolStripStatusLabel1.Name = "toolStripStatusLabel1";
            this.toolStripStatusLabel1.Size = new System.Drawing.Size(59, 25);
            this.toolStripStatusLabel1.Text = "Ready...";
            // 
            // Form1
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1505, 864);
            this.Controls.Add(this.statsFlowLayoutPanel);
            this.Controls.Add(this.btnOpenBlockedTitlesFile);
            this.Controls.Add(this.btnReloadBlockedTitles);
            this.Controls.Add(this.chkSkipStrictNameFiltering);
            this.Controls.Add(this.chkEnableCategoryMoving);
            this.Controls.Add(this.btnClearAiCache);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.label1);
            this.Controls.Add(this.txtOllamaModel);
            this.Controls.Add(this.txtOllamaUrl);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.progressBar1);
            this.Controls.Add(this.logTextBox);
            this.Controls.Add(this.btnApplyChanges);
            this.Controls.Add(this.btnProcessBooks);
            this.Controls.Add(this.dataGridView1);
            this.Controls.Add(this.txtDirectory);
            this.Controls.Add(this.btnSelectDirectory);
            this.Controls.Add(this.statusStrip1);
            this.Name = "Form1";
            this.Text = "eBook Organizer";
            ((System.ComponentModel.ISupportInitialize)(this.dataGridView1)).EndInit();
            this.statsFlowLayoutPanel.ResumeLayout(false);
            this.statsFlowLayoutPanel.PerformLayout();
            this.statusStrip1.ResumeLayout(false);
            this.statusStrip1.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private Button btnSelectDirectory;
        private TextBox txtDirectory;
        private FolderBrowserDialog folderBrowserDialog1;
        private DataGridView dataGridView1;
        private Button btnProcessBooks;
        private Button btnApplyChanges;
        private TextBox logTextBox;
        private ProgressBar progressBar1;
        private Button btnCancel;
        private TextBox txtOllamaUrl;
        private TextBox txtOllamaModel;
        private Label label1;
        private Label label2;
        private Button btnClearAiCache;
        private CheckBox chkEnableCategoryMoving;
        private CheckBox chkSkipStrictNameFiltering;
        private Button btnReloadBlockedTitles;
        private Button btnOpenBlockedTitlesFile;
        private FlowLayoutPanel statsFlowLayoutPanel;
        private Label lblErrorCount;
        private Label lblFailedCount;
        private Label lblCorrectCount;
        private Label lblProgressStats;
        private StatusStrip statusStrip1;
        private ToolStripStatusLabel toolStripStatusLabel1;
    }
}