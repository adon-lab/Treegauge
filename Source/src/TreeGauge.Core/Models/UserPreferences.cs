using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace TreeGaugeCore
{
    // =========================================================================
    // PRÉFÉRENCES UTILISATEUR & UTILITAIRES VISUELS WPF (C# 5)
    // =========================================================================
    public class UserPreferences
    {
        public int DetailsPageSize { get; set; }
        public int AnomPageSize { get; set; }
        public int DupPageSize { get; set; }
        public int ArchPageSize { get; set; }
        public int DiffPageSize { get; set; }

        public string AgeVal1 { get; set; }
        public int AgeUnit1 { get; set; }
        public string AgeVal2 { get; set; }
        public int AgeUnit2 { get; set; }
        public string AgeVal3 { get; set; }
        public int AgeUnit3 { get; set; }
        public string AgeVal4 { get; set; }
        public int AgeUnit4 { get; set; }
        public string AgeVal5 { get; set; }
        public int AgeUnit5 { get; set; }
        public string AgeVal6 { get; set; }
        public int AgeUnit6 { get; set; }

        public string RateFiler { get; set; }
        public string RateSharePoint { get; set; }
        public string RateNetApp { get; set; }
        public string RateArchive { get; set; }
        public string CostYears { get; set; }
        public int CostArchiveMonths { get; set; }
        public string SelectedCostSolution { get; set; }
        public string CostChartMetric { get; set; }
        public string CostChartStyle { get; set; }
        public bool CostUseAccess { get; set; }
        public bool IsDarkTheme { get; set; }
        public string ThemeMode { get; set; }
        public string CustomThemeColor { get; set; }
        public string UiFontSize { get; set; }
        public int AuditAutoRotateMb { get; set; }

        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }
        public List<string> TabOrder { get; set; }
        public string PreferredAiTool { get; set; }
        public string PreferredAiCustomUrl { get; set; }
        public string PreferredAiLocalPath { get; set; }
        public string PreferredAiLocalName { get; set; }
        public string LastAiExportDir { get; set; }
        public string GlobalExportDir { get; set; }
        public bool AutoSaveToGlobalExportDir { get; set; }
        public bool OpenHtmlAfterExport { get; set; }
        public bool CheckUpdatesOnStartup { get; set; }
        public string StorageExplorerPath { get; set; }
        public string PreferredSharePointMode { get; set; }
        public string Language { get; set; }
        public bool OwnersTabPosV40Migrated { get; set; }
        public bool RatesMonthlyV43Migrated { get; set; }

        public UserPreferences()
        {
            DetailsPageSize = 100;
            AnomPageSize = 100;
            DupPageSize = 100;
            ArchPageSize = 100;
            DiffPageSize = 100;

            AgeVal1 = "1"; AgeUnit1 = 0;
            AgeVal2 = "1"; AgeUnit2 = 1;
            AgeVal3 = "1"; AgeUnit3 = 2;
            AgeVal4 = "6"; AgeUnit4 = 2;
            AgeVal5 = "1"; AgeUnit5 = 3;
            AgeVal6 = "2"; AgeUnit6 = 3;

            RateFiler = "0,13";
            RateSharePoint = "0,04";
            RateNetApp = "0,036";
            RateArchive = "0,006";
            CostYears = "2";
            CostArchiveMonths = 24;
            SelectedCostSolution = "NetApp";
            CostChartMetric = "Cost";
            CostChartStyle = "Double";
            CostUseAccess = true;
            IsDarkTheme = false;
            ThemeMode = "System";
            CustomThemeColor = "#1E3A5F";
            UiFontSize = "Normal";
            AuditAutoRotateMb = 5;

            WindowLeft = double.NaN;
            WindowTop = double.NaN;
            WindowWidth = 1400;
            WindowHeight = 840;
            WindowMaximized = false;
            TabOrder = new List<string>();
            PreferredAiTool = "Copilot";
            PreferredAiCustomUrl = "";
            PreferredAiLocalPath = "";
            PreferredAiLocalName = "";
            LastAiExportDir = "";
            GlobalExportDir = "";
            AutoSaveToGlobalExportDir = true;
            OpenHtmlAfterExport = true;
            StorageExplorerPath = "";
            PreferredSharePointMode = "OneDrive";
            Language = "fr";
        }
    }
}
