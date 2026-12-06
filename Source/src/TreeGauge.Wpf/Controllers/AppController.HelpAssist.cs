using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal sealed class ToolHelpTopic
    {
        public string Key { get; set; }
        public string Icon { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string[] Bullets { get; set; }
        public string WarningTitle { get; set; }
        public string WarningBody { get; set; }
    }

    internal partial class AppController
    {
        internal ToolHelpTopic GetToolHelpTopic(string topicKey)
        {
            bool en = (_uiLanguage == "en");
            string k = (topicKey ?? "Main").Trim();

            if (string.Equals(k, "Graphique", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Graphique",
                    Icon = "📊",
                    Title = en ? "Charts & 3D Proportional Map" : "Graphiques & Carte proportionnelle 3D",
                    Subtitle = en
                        ? "Visualize folder distribution instantly, drill down interactively and zoom into tiny file types."
                        : "Visualisez instantanément la répartition du volume et zoomez sur les plus petites catégories.",
                    Bullets = en ? new string[]
                    {
                        "Bar chart: top 25 subfolders sorted by size; click any bar to enter the folder.",
                        "3D Pie chart: click a slice once to explode it, click again to open the subfolder.",
                        "3D Proportional Map (Treemap): up to 48 file extensions in 3D relief. Use the mouse wheel to zoom (100% -> 1000%) directly on tiny cards to read full labels, drag to pan, and click any card to list its files below (with horizontal scroll for long paths)."
                    } : new string[]
                    {
                        "Barres : affiche les 25 plus gros sous-dossiers ; cliquez sur une barre pour y entrer.",
                        "Camembert 3D : 1er clic pour détacher un quartier, 2e clic pour descendre dans le dossier.",
                        "Carte 3D (Extensions) : jusqu'à 48 extensions en relief 3D. Utilisez la molette pour zoomer (100 % → 1 000 %) sur les plus petites cartes afin d'en lire le détail, glissez pour vous déplacer, et cliquez sur une carte pour lister ses fichiers (avec défilement latéral sur les chemins longs)."
                    }
                };
            }

            if (string.Equals(k, "Details", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "Extensions", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "Age", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "Top100", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "Historique", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Details",
                    Icon = "📋",
                    Title = en ? "Exploration Tabs (Details, Extensions, Age, Top 100, History)" : "Onglets d'analyse (Détails, Extensions, Âge, Top 100, Historique)",
                    Subtitle = en
                        ? "All tabs run non-blocking in the background and stay synchronized with the left folder tree."
                        : "Tous les onglets calculent en arrière-plan sans bloquer l'interface et suivent le dossier choisi à gauche.",
                    Bullets = en ? new string[]
                    {
                        "Horizontal scroll on long paths: every file/folder list automatically activates a horizontal scrollbar so you can pan right and read complete 255+ character paths.",
                        "Details: sortable paginated listing (real size, allocated size, dates, owner) with Size/Age heatmaps, double-click navigation and full right-click menu.",
                        "Extensions & Age: breakdown by exact extension or file family, and 3D inactivity brackets (Last Modified or Last Accessed). Click any row or bar to list matching files below.",
                        "Top 100 & History: instantly spot the 100 largest files (O(N log K) priority queue) and track folder volume growth across scans."
                    } : new string[]
                    {
                        "Défilement latéral des chemins longs : toutes les listes de fichiers et dossiers disposent d'une barre horizontale automatique permettant de lire l'intégralité des chemins longs.",
                        "Détails : liste paginée et triable (taille réelle, allouée, dates, propriétaire) avec coloration taille/âge, double-clic et menu clic droit complet.",
                        "Extensions & Âge : répartition par extension ou grande famille, et tranches d'inactivité 3D (Dernière modification ou Dernier accès). Cliquez une ligne ou barre pour inspecter les fichiers.",
                        "Top 100 & Historique : repérez instantanément les 100 fichiers les plus volumineux et suivez l'évolution du volume dans le temps."
                    }
                };
            }

            if (string.Equals(k, "Proprietaires", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Proprietaires",
                    Icon = "👤",
                    Title = en ? "Owners & Last Saved By Analysis (100% Exact Totals)" : "Analyse Propriétaires & Dernier enregistrement (100 % cohérent)",
                    Subtitle = en
                        ? "Non-blocking multi-threaded analysis with Creator vs Last Saved By tracking and zero dropped files."
                        : "Analyse rapide en arrière-plan affichant le Créateur, le Dernier enregistrement et 100 % des fichiers du dossier.",
                    Bullets = en ? new string[]
                    {
                        "Last Saved By column: right next to Owner, displays the name of the person who performed the most recent save (with +N indicator if multiple editors modified files) — searchable via the filter bar.",
                        "All files period option: the Period dropdown lets you choose « All files » (no age cutoff) in addition to > 1, > 2, > 3, and > 5 years.",
                        "100% exact file-count coherence: files without an identifiable human owner (e.g. BUILTIN\\Administrators, SYSTEM, Unknown) are never silently dropped — they are grouped under « (Non identifié / Système) » so totals match the folder's exact file count.",
                        "Fast background engine: parallel folder NTFS owner resolution + parallel Office metadata reading (up to 10,000 docs) + instant RAM file listing when clicking any owner."
                    } : new string[]
                    {
                        "Colonne « Dernier enregistrement » : affiche directement le nom de la dernière personne ayant enregistré un fichier pour ce propriétaire (avec +N si plusieurs éditeurs) — filtrable via la barre de recherche.",
                        "Période « Tous les fichiers » : le sélecteur de période permet désormais de choisir « Tous les fichiers » (sans filtre d'âge) en plus de > 1, > 2, > 3 et > 5 ans.",
                        "Cohérence exacte 100 % des fichiers : les fichiers sans utilisateur humain identifiable (ex. Administrateurs, SYSTEM, Inconnu) ne sont plus ignorés silencieusement mais regroupés sous « (Non identifié / Système) » afin que le total corresponde exactement au dossier.",
                        "Exécution fluide en arrière-plan : résolution parallèle des propriétaires de dossiers + lecture parallèle des métadonnées Office (jusqu'à 10 000 documents) et affichage instantané des fichiers au clic."
                    }
                };
            }

            if (string.Equals(k, "Anomalies", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Anomalies",
                    Icon = "⚠️",
                    Title = en ? "Anomalies & Practical Guide to Shortening Long Paths" : "Anomalies & Méthode pour raccourcir les chemins longs",
                    Subtitle = en
                        ? "Filter dynamically by anomaly type, scroll full paths horizontally, and clean up safely before migration."
                        : "Filtrez dynamiquement par catégorie, faites défiler les chemins longs latéralement et préparez sereinement vos migrations.",
                    Bullets = en ? new string[]
                    {
                        "Dynamic category checkboxes: toggle Empty folders, Empty files (0 B), Temp & Office (~$, .tmp, .bak) and Paths > 255 chars on/off with live counts and instant grid refresh.",
                        "Full horizontal scroll: pan right in the grid to read the entire 255+ character path without truncation.",
                        "100% complete CSV export: all anomalies are exported with zero row cap (no 2,000 or 5,000 limit).",
                        "5-step method to shorten long paths while keeping your folder tree: (1) shorten top-level folder names first for maximum leverage, (2) remove words repeated between parent folder, subfolder and filename, (3) apply consistent short abbreviations (Docs, Admin, HR, Fin), (4) trim verbose version suffixes (_v2_final_OK), (5) validate a Before/After rename table with the team."
                    } : new string[]
                    {
                        "Sélection dynamique par type : cochez/décochez librement Dossiers vides, Fichiers vides (0 o), Temporaires & Office (~$, .tmp, .bak) et Chemins > 255 car. avec compteurs en direct.",
                        "Défilement latéral complet : utilisez la barre horizontale en bas du tableau pour lire l'intégralité des chemins longs sans coupure.",
                        "Export CSV 100 % complet : toutes les anomalies sont exportées sans aucune limite de lignes.",
                        "Méthode simple en 5 étapes pour raccourcir les chemins longs TOUT EN GARDANT L'ARBORESCENCE : (1) raccourcir d'abord les noms des grands dossiers en haut, (2) supprimer les mots répétés entre dossier parent, sous-dossier et nom de fichier, (3) adopter quelques abréviations homogènes (Docs, Admin, Compta, RH), (4) alléger les noms de fichiers à rallonge (_v2_final_definitif), (5) valider un tableau Avant/Après avec l'équipe."
                    },
                    WarningTitle = en ? "💡 Why shorten paths > 255 characters?" : "💡 Pourquoi traiter les chemins > 255 caractères ?",
                    WarningBody = en
                        ? "Paths exceeding ~220–255 characters can prevent files from opening, copying or syncing cleanly into SharePoint Online / OneDrive. Treating top-level folder names first fixes hundreds of paths at once without changing your folder organization."
                        : "Des dossiers trop imbriqués aux noms très longs peuvent bloquer l'ouverture, la copie ou la synchronisation vers SharePoint / OneDrive. Raccourcir un seul dossier parent en haut de l'arborescence corrige d'un coup des centaines de chemins sans changer le classement."
                };
            }

            if (string.Equals(k, "Comparaison", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "Doublons", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Comparaison",
                    Icon = "⚖️",
                    Title = en ? "Snapshot Comparison (Diff) & Duplicate Finder" : "Comparaison de Snapshots (Scan A / Scan B) & Doublons",
                    Subtitle = en
                        ? "Compare storage evolution between two dates and reclaim wasted space from duplicate files."
                        : "Comparez l'évolution entre deux dates et récupérez l'espace gaspillé par les fichiers en double.",
                    Bullets = en ? new string[]
                    {
                        "Snapshot Comparison (Scan A vs Scan B): save a signed snapshot (.tgsnap) from the top camera button, then load two snapshots to see added, removed and modified folders/files with exact deltas.",
                        "Folder & File Diff views: toggle between folder summary and file-level details, filter by status (Added / Removed / Modified), pan long relative paths horizontally, and export to CSV.",
                        "Duplicates (1 to 3 folders): choose Fast mode (Name + Size, also works on SharePoint) or Real Content mode (zero-LOH 3-stage parallel SHA-256 with live 0% -> 100% progress bar).",
                        "Safe Recycle Bin cleanup: click « Auto-check duplicates » to keep 1 copy per group before sending redundant copies to the Windows Recycle Bin (logged in Audit)."
                    } : new string[]
                    {
                        "Comparaison de Snapshots (Scan A vs Scan B) : capturez un instantané signé (.tgsnap) via le bouton Appareil photo en haut, puis comparez deux dates pour voir ajouts, suppressions et deltas de volume.",
                        "Vues Dossiers & Fichiers : basculez entre synthèse par dossier et détail par fichier, filtrez par statut (Ajouté / Supprimé / Modifié), faites défiler les chemins longs et exportez en CSV.",
                        "Doublons (1 à 3 dossiers) : mode Rapide (Nom + Taille, compatible SharePoint) ou Contenu réel (SHA-256 parallèle en 3 étapes sans pic RAM avec barre 0 % → 100 %).",
                        "Nettoyage sécurisé : cliquez sur « Cocher automatiquement les doublons » pour conserver 1 exemplaire par groupe avant l'envoi vers la Corbeille (tracé dans l'Audit)."
                    }
                };
            }

            if (string.Equals(k, "Cout", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Cout",
                    Icon = "💶",
                    Title = en ? "Cost Simulation & Storage Governance" : "Simulation Coûts & Gouvernance Stockage",
                    Subtitle = en
                        ? "Compare 5 storage scenarios (€/GB/month) with a smooth month-by-month archiving slider."
                        : "Comparez 5 scénarios (€/Go/mois) grâce au curseur fluide mois par mois et estimez vos économies sur 1 an et 3 ans.",
                    Bullets = en ? new string[]
                    {
                        "Smooth sticky archiving slider: glide month by month from « No archiving (0%) » -> « > 1 month .. > 5 years » -> « Full archiving (100%) » based on Last Modified or Last Accessed date.",
                        "Adjustable monthly rates (€/GB/month): Filer (0.13), SharePoint (0.04), NetApp (0.036) and Azure Archive (0.006) — automatically projected per month, per year and over 3 years.",
                        "5 visual views: Dual Volume+Cost bars, √-scaled archive zoom, Waterfall savings, Donut Live/Archive split, and Volume comparison."
                    } : new string[]
                    {
                        "Curseur fluide épinglé en haut : glissez mois par mois de « Pas d'archivage (0 %) » → « > 1 mois .. > 5 ans » → « Archivage complet (100 %) » selon la dernière modification ou le dernier accès.",
                        "Tarifs mensuels personnalisables (€/Go/mois) : Filer (0,13), SharePoint (0,04), NetApp (0,036) et Azure Archive (0,006) — projections automatiques par mois, par an et sur 3 ans.",
                        "5 vues graphiques : Double barre Volume+Coût, Zoom Archive (√), Cascade Économies, Anneau Live/Archive et Volume."
                    },
                    WarningTitle = en ? "ℹ️ Enterprise Governance Rule" : "ℹ️ Règle de gouvernance stockage",
                    WarningBody = en
                        ? "SharePoint Online is the priority target for standard collaborative & office documents. NetApp should only be used for data incompatible with SharePoint (heavy CAD/CAM files, databases, local line-of-business apps)."
                        : "SharePoint Online est la cible prioritaire pour les documents courants et collaboratifs. La solution NetApp ne doit être utilisée que pour les données non compatibles avec SharePoint (fichiers techniques lourds, bases de données, applicatifs métiers locaux)."
                };
            }

            if (string.Equals(k, "Archivage", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, "MirrorWizard", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "Archivage",
                    Icon = "📦",
                    Title = en ? "Archiving Guide — Mirror Wizard & Azure Storage" : "Guide d'Archivage — Assistant Miroir & Azure Storage",
                    Subtitle = en
                        ? "Archive inactive files safely while leaving active living files untouched, with full long-path (>260 chars) support."
                        : "Archivez uniquement les fichiers anciens sans toucher aux documents actifs, avec support natif des chemins longs (> 260 car.).",
                    Bullets = en ? new string[]
                    {
                        "Mirror Archiving Wizard (by age): pick any source folder via the searchable folder-tree browser, select a temporary local archiving folder, and move/copy ONLY inactive files while preserving the exact folder tree and leaving all active files untouched.",
                        "Upload to Azure Storage: upload the mirrored folders with the 3-tab interactive offline HTML + CSV index, keeping the exact same hierarchy so future searches stay effortless.",
                        "Summary Audit Logging: every archiving batch logs 1 concise summary line in TreeGauge_DeleteAudit.csv (auto-rotated to ZIP > 5 MB) while full file details remain in each archive's HTML/CSV index.",
                        "Direct selection archiving: check folders/files directly in the Archiving tab for local Move/Copy/Smart ZIP or direct Azure Storage transfer index."
                    } : new string[]
                    {
                        "Assistant Archivage Miroir (par âge) : choisissez le dossier source via l'explorateur d'arborescence intégré, sélectionnez un dossier temporaire local, puis déplacez/copiez UNIQUEMENT les fichiers inactifs en gardant exactement le même classement (tous les fichiers vivants restent en place).",
                        "Transfert vers Azure Storage : transférez les dossiers préparés dans Azure Storage Explorer avec l'index HTML interactif (3 onglets) et le CSV, en conservant exactement la même arborescence.",
                        "Audit en mode synthèse : chaque lot d'archivage inscrit 1 seule ligne lisible dans TreeGauge_DeleteAudit.csv (rotation ZIP auto > 5 Mo), tout en conservant le détail complet dans l'index HTML/CSV de l'archive.",
                        "Archivage direct sur sélection : cochez des dossiers/fichiers pour un archivage local (Déplacer / Copier / ZIP rapide) ou un index de transfert Azure Storage."
                    },
                    WarningTitle = en ? "💡 Best Practice — Keep the exact folder tree" : "💡 Conseil clé — Conservez le même classement",
                    WarningBody = en
                        ? "Always keep the exact same folder/subfolder tree in Azure Storage as on the original storage so the offline HTML index matches every path and future restores stay immediate."
                        : "Conservez exactement la même arborescence de dossiers dans Azure Storage que sur vos données d'origine afin que l'index HTML hors-ligne corresponde parfaitement et facilite toute recherche ou restauration future."
                };
            }

            if (string.Equals(k, "AiRisk", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "AiRisk",
                    Icon = "🛡️",
                    Title = en ? "AI Disclaimer & Microsoft 365 Copilot Confidentiality" : "Clause IA & Confidentialité Microsoft 365 Copilot",
                    Subtitle = en
                        ? "Mandatory governance & security rules for the 2 Word (.docx) Copilot reports in TreeGauge."
                        : "Règles de gouvernance et de confidentialité applicables aux 2 rapports Word (.docx) Copilot.",
                    Bullets = en ? new string[]
                    {
                        "100% local generation: TreeGauge NEVER sends files or data over the Internet. Every CSV pack and Word prompt is generated strictly locally on your workstation.",
                        "Enterprise Microsoft 365 Copilot only: use generated packs exclusively inside your corporate Microsoft 365 Copilot (auto-detected desktop app or internal web https://m365.cloud.microsoft/chat). Never upload internal data to third-party AI tools.",
                        "Optional DLP Pseudonymization: check « DIR_001 / FILE_0001 » masking in the dialog to anonymize folder/file names while keeping the confidential mapping CSV strictly local.",
                        "Safe exports: UTF-8 BOM CSV with Excel formula-injection neutralization and 100% offline HTML reports (strict CSP)."
                    } : new string[]
                    {
                        "Génération 100 % locale : TreeGauge n'envoie aucune donnée sur Internet. Chaque pack CSV et son prompt Word (.docx) sont créés uniquement sur votre poste.",
                        "Usage exclusif Microsoft 365 Copilot interne : utilisez ces fichiers uniquement dans votre client Microsoft 365 Copilot d'entreprise (application locale détectée automatiquement ou Web interne https://m365.cloud.microsoft/chat). Ne déposez jamais de données internes sur un outil tiers.",
                        "Pseudonymisation DLP optionnelle : cochez « DIR_001 / FILE_0001 » pour anonymiser les noms de dossiers et fichiers (le tableau de correspondance reste strictement local).",
                        "Sécurité des exports : encodage UTF-8 BOM anti-injection de formules Excel et rapports HTML 100 % hors-ligne (CSP stricte)."
                    },
                    WarningTitle = en ? "⚠️ Non-Responsibility Clause" : "⚠️ Clause de non-responsabilité",
                    WarningBody = en
                        ? "AI-generated Word (.docx) reports, savings figures and action plans are indicative only and may contain errors or approximations. TreeGauge and its publisher disclaim any responsibility for decisions made from AI outputs — human review and verification remain mandatory."
                        : "Les rapports Word (.docx), chiffrages et plans d'action produits par Copilot sont fournis à titre indicatif. Une IA peut commettre des erreurs ou approximations : l'éditeur de TreeGauge décline toute responsabilité quant aux décisions prises sur la base des sorties IA. Vérifiez toujours les chiffres avant toute action."
                };
            }

            if (string.Equals(k, "ExportsIA", StringComparison.OrdinalIgnoreCase))
            {
                return new ToolHelpTopic
                {
                    Key = "ExportsIA",
                    Icon = "📤",
                    Title = en ? "Exports & 2 Pedagogical Word (.docx) Copilot Reports" : "Exports & 2 Rapports Word (.docx) Pédagogiques Copilot",
                    Subtitle = en
                        ? "Streamlined and accessible: Full Report & Simplified Report with explicit archiving horizon and live 0% -> 100% progress."
                        : "Clair et accessible : Rapport complet & Rapport simplifié avec échéance d'archivage explicite et progression en direct.",
                    Bullets = en ? new string[]
                    {
                        "Analyzed folder & explicit Archiving Horizon: pick any analyzed folder directly from the top banner and choose your exact Archiving Horizon (> 6M, > 1Y, > 2Y, > 3Y, > 5Y, or 100% Full) + date criterion (Last Modified / Last Accessed). Both reports clearly state this horizon throughout.",
                        "Report 1 — Full Report (Word .docx): generates complete untruncated CSVs (Details, Extensions, Age, Top 100, 5-Scenario Costs, Archivable Folders, 100% Anomalies + simple 5-step long-path shortening guide, Duplicates) and instructs Copilot to output a clear, pedagogical Word (.docx) report.",
                        "Report 2 — Simplified Report (Word .docx): highlights the main messages on volume to archive at the selected horizon, associated savings and priority folders.",
                        "Live 0% -> 100% progress bar: displays the exact active step, current CSV file, row count progress, elapsed time and a Cancel button during generation.",
                        "Global HTML Report (12 tabs), Full Audit Pack & individual CSVs (100% untruncated) remain available right below."
                    } : new string[]
                    {
                        "Dossier analysé & Échéance d'archivage explicite : choisissez le dossier analysé directement dans le bandeau supérieur et réglez l'échéance d'archivage (> 6 mois, > 1 an, > 2 ans, > 3 ans, > 5 ans ou 100 % complet) ainsi que le critère (Sans modification / Sans accès). Cette échéance est précisée dans chaque tableau et section des rapports.",
                        "Rapport 1 — Rapport complet (Word .docx) : génère tous les CSV complets sans troncature (Détails, Extensions, Âge, Top 100, Coûts 5 scénarios, Dossiers archivables, 100 % des Anomalies + guide simple en 5 étapes pour raccourcir les chemins longs, Doublons) avec un prompt clair demandant un fichier Word (.docx) téléchargeable.",
                        "Rapport 2 — Rapport simplifié (Word .docx) : reprend les principaux messages de volume à archiver selon l'échéance sélectionnée, les économies associées et les dossiers prioritaires.",
                        "Barre de progression réelle (0 % → 100 %) : affiche en temps réel l'étape en cours, le CSV en cours d'écriture, le nombre de lignes, le temps écoulé et un bouton Annuler.",
                        "Le Rapport HTML Global (12 onglets), le Pack Audit Complet et tous les exports CSV individuels (sans limite de lignes) restent disponibles juste en dessous."
                    },
                    WarningTitle = en ? "🛡️ Confidentiality & Security" : "🛡️ Confidentialité & Sécurité",
                    WarningBody = en
                        ? "Zero data sent externally by TreeGauge. Packs are meant strictly for internal Microsoft 365 Copilot (optional DLP masking available). Human verification is required on all AI outputs."
                        : "Aucune donnée envoyée vers Internet par TreeGauge. Usage réservé à Microsoft 365 Copilot interne (pseudonymisation DLP optionnelle). Relecture humaine indispensable avant toute décision."
                };
            }

            // Default: Main Overview Guide
            return new ToolHelpTopic
            {
                Key = "Main",
                Icon = "💡",
                Title = en
                    ? ("TreeGauge 1.0.0 (" + (IsNet8Runtime() ? ".NET 8" : ".NET Framework 4.8") + ") — Quick Tips & Tools Overview")
                    : ("TreeGauge 1.0.0 (" + (IsNet8Runtime() ? ".NET 8" : ".NET Framework 4.8") + ") — Tips & Guide rapide des outils"),
                Subtitle = en
                    ? "Fast, non-blocking storage analysis for Local drives, SMB shares and SharePoint — with built-in security & Word (.docx) Copilot reports."
                    : "Analyse rapide et non bloquante (Local, SMB, SharePoint) — sécurité renforcée et rapports Word (.docx) pédagogiques.",
                Bullets = en ? new string[]
                {
                    "Top toolbar: pick a local/SMB folder or SharePoint library (OneDrive sync or WebView2 SSO), Run / Pause / Stop scan, capture a Snapshot (.tgsnap), open the Audit Report / Purge viewer, or adjust Theme (Auto / Light / Dark / Custom Color) and Font Size (90%–124%).",
                    "Non-blocking background engine: all heavy tabs and AI exports run off the UI thread with live progress bars and completion notifications — keep browsing freely while TreeGauge works.",
                    "Horizontal scroll everywhere: pan right on Anomalies and every file/folder grid to read complete 255+ character paths without clipping.",
                    "Contextual Tips (💡 / F1): click the Tips lightbulb or press F1 from any tab to open the dedicated guide for the active tool."
                } : new string[]
                {
                    "Barre supérieure : sélectionnez un dossier local/SMB ou SharePoint (OneDrive synchronisé ou WebView2 SSO), pilotez l'analyse, capturez un Snapshot (.tgsnap), consultez/purgez le journal d'Audit, ou ajustez le Thème (Auto / Clair / Sombre / Couleur perso) et la Taille de police (90 %–124 %).",
                    "Traitements non bloquants : tous les onglets lourds et les exports IA tournent en arrière-plan avec barre de progression et notification de fin — continuez à naviguer librement.",
                    "Défilement latéral généralisé : faites défiler horizontalement dans Anomalies et toutes les listes de fichiers/dossiers pour lire l'intégralité des chemins > 255 caractères.",
                    "Tips contextuels (💡 / F1) : cliquez sur l'ampoule Tips ou appuyez sur F1 depuis n'importe quel onglet pour ouvrir directement le guide de l'outil actif."
                }
            };
        }

        internal string GetActiveTabHelpKey()
        {
            var tc = Ctrl<TabControl>("MainTabs");
            var ti = tc != null ? tc.SelectedItem as TabItem : null;
            string tag = (ti != null && ti.Tag != null) ? Convert.ToString(ti.Tag) : "";
            if (string.IsNullOrWhiteSpace(tag) || tag == "Changelog" || tag == "Aide") return "Main";
            return tag;
        }

        internal void ShowActiveTabHelpDialog()
        {
            ShowToolHelpDialog(GetActiveTabHelpKey(), MainWindow);
        }

        internal void ShowToolHelpDialog(string topicKey, Window ownerWin = null)
        {
            var dlg = BuildToolHelpDialogWindow(topicKey, ownerWin);
            dlg.ShowDialog();
        }

        internal Window BuildToolHelpDialogWindow(string topicKey, Window ownerWin = null)
        {
            bool en = (_uiLanguage == "en");
            string bgApp = GetActiveThemeHex("BgApp", _isDarkTheme ? "#202020" : "#F3F5F9");
            string bgCard = GetActiveThemeHex("BgSurface", _isDarkTheme ? "#2B2B2B" : "#FFFFFF");
            string bgHdr = GetActiveThemeHex("BgHeader", _isDarkTheme ? "#252525" : "#F8FAFC");
            string bdCard = GetActiveThemeHex("BorderStrong", _isDarkTheme ? "#4A4A4A" : "#CBD5E1");
            string fgPri = GetActiveThemeHex("FgPrimary", _isDarkTheme ? "#FFFFFF" : "#0F172A");
            string fgSec = GetActiveThemeHex("FgSecondary", _isDarkTheme ? "#E2E8F0" : "#334155");
            string fgMut = GetActiveThemeHex("FgMuted", _isDarkTheme ? "#BDBDBD" : "#475569");
            string bgSec = GetActiveThemeHex("BgInput", _isDarkTheme ? "#323232" : "#FFFFFF");
            string accBg = GetActiveThemeHex("AccentBrush", "#2563EB");
            string accBd = GetActiveThemeHex("AccentBorderBrush", "#1D4ED8");
            string accFg = GetActiveThemeHex("FgOnAccent", "#FFFFFF");
            string bgWarn = GetActiveThemeHex("BgBtnWarn", _isDarkTheme ? "#3D3118" : "#FEF3C7");
            string bdWarn = GetActiveThemeHex("BdBtnWarn", _isDarkTheme ? "#B3831E" : "#F59E0B");
            string fgWarn = GetActiveThemeHex("FgBtnWarn", _isDarkTheme ? "#FFE082" : "#92400E");

            string winTitle = en ? "TreeGauge 1.0.0 — Tips & Tool Guide" : "TreeGauge 1.0.0 — Tips & Aide contextuelle";

            string xaml =
"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
"Title=\"" + XmlEsc(winTitle) + "\" Width=\"710\" MaxHeight=\"660\" SizeToContent=\"Height\" WindowStartupLocation=\"CenterOwner\" ResizeMode=\"NoResize\" ShowInTaskbar=\"False\" Background=\"" + bgApp + "\" Foreground=\"" + fgPri + "\" FontFamily=\"Segoe UI\">" +
"<StackPanel Margin=\"16\">" +

"<!-- BARRE DE NAVIGATION RAPIDE PAR OUTIL -->" +
"<Border Background=\"" + bgHdr + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"9,7\" Margin=\"0,0,0,10\">" +
"<WrapPanel x:Name=\"HelpTopicNavPanel\" Orientation=\"Horizontal\"/>" +
"</Border>" +

"<!-- CONTENU DU GUIDE SÉLECTIONNÉ -->" +
"<Border Background=\"" + bgCard + "\" BorderBrush=\"" + bdCard + "\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"15,12\" Margin=\"0,0,0,12\">" +
"<ScrollViewer VerticalScrollBarVisibility=\"Auto\" MaxHeight=\"410\"><StackPanel>" +
"<TextBlock x:Name=\"LblHelpTopicTitle\" Text=\"\" FontSize=\"15.5\" FontWeight=\"Bold\" Foreground=\"" + fgPri + "\" TextWrapping=\"Wrap\"/>" +
"<TextBlock x:Name=\"LblHelpTopicSub\" Text=\"\" FontSize=\"12\" Foreground=\"" + fgMut + "\" TextWrapping=\"Wrap\" Margin=\"0,3,0,10\"/>" +
"<StackPanel x:Name=\"HelpBulletsPanel\"/>" +
"<Border x:Name=\"BrdHelpWarn\" Visibility=\"Collapsed\" Background=\"" + bgWarn + "\" BorderBrush=\"" + bdWarn + "\" BorderThickness=\"1.2\" CornerRadius=\"7\" Padding=\"11,8\" Margin=\"0,10,0,0\"><StackPanel>" +
"<TextBlock x:Name=\"LblHelpWarnTitle\" Text=\"\" FontSize=\"12\" FontWeight=\"Bold\" Foreground=\"" + fgWarn + "\" Margin=\"0,0,0,3\"/>" +
"<TextBlock x:Name=\"LblHelpWarnBody\" Text=\"\" FontSize=\"11.5\" Foreground=\"" + fgWarn + "\" TextWrapping=\"Wrap\"/>" +
"</StackPanel></Border>" +
"</StackPanel></ScrollViewer></Border>" +

"<DockPanel><Button x:Name=\"BtnHelpClose\" DockPanel.Dock=\"Right\" Content=\"" + XmlEsc(en ? "Close" : "Fermer") + "\" Width=\"100\" Height=\"30\" Background=\"" + accBg + "\" Foreground=\"" + accFg + "\" BorderBrush=\"" + accBd + "\" FontWeight=\"SemiBold\" IsDefault=\"True\" IsCancel=\"True\"/>" +
"<TextBlock Text=\"" + XmlEsc(en ? "Tip: press F1 at any time for help on the active tab." : "Astuce : appuyez sur F1 à tout moment pour ouvrir les tips de l'onglet actif.") + "\" FontSize=\"11\" Foreground=\"" + fgMut + "\" VerticalAlignment=\"Center\"/></DockPanel>" +
"</StackPanel></Window>";

            var dlg = Program.LoadXamlWindow(xaml);
            ApplyUiFontScaleToWindow(dlg);
            Window resolvedOwner = ownerWin ?? ((MainWindow != null && MainWindow.IsVisible) ? MainWindow : null);
            if (resolvedOwner != null && resolvedOwner.IsVisible) dlg.Owner = resolvedOwner;
            dlg.SourceInitialized += delegate { try { IntPtr h = new WindowInteropHelper(dlg).Handle; if (h != IntPtr.Zero) ThemeHelper.SetTitleBarDarkMode(h, _isDarkTheme); } catch { } };

            var navPanel = dlg.FindName("HelpTopicNavPanel") as WrapPanel;
            var lblTitle = dlg.FindName("LblHelpTopicTitle") as TextBlock;
            var lblSub = dlg.FindName("LblHelpTopicSub") as TextBlock;
            var bulletsPanel = dlg.FindName("HelpBulletsPanel") as StackPanel;
            var brdWarn = dlg.FindName("BrdHelpWarn") as Border;
            var lblWarnT = dlg.FindName("LblHelpWarnTitle") as TextBlock;
            var lblWarnB = dlg.FindName("LblHelpWarnBody") as TextBlock;

            var navButtons = new List<Tuple<string, Button>>();
            Action<string> renderTopic = delegate(string key)
            {
                var topic = GetToolHelpTopic(key);
                if (lblTitle != null) lblTitle.Text = topic.Icon + "  " + topic.Title;
                if (lblSub != null) lblSub.Text = topic.Subtitle;
                if (bulletsPanel != null)
                {
                    bulletsPanel.Children.Clear();
                    if (topic.Bullets != null)
                    {
                        foreach (string b in topic.Bullets)
                        {
                            var row = new Border
                            {
                                Background = HexBrush(bgHdr),
                                BorderBrush = HexBrush(bdCard),
                                BorderThickness = new Thickness(0.8),
                                CornerRadius = new CornerRadius(6),
                                Padding = new Thickness(10, 7, 10, 7),
                                Margin = new Thickness(0, 0, 0, 6)
                            };
                            row.Child = new TextBlock
                            {
                                Text = "• " + b,
                                FontSize = 12,
                                Foreground = HexBrush(fgSec),
                                TextWrapping = TextWrapping.Wrap
                            };
                            bulletsPanel.Children.Add(row);
                        }
                    }
                }
                if (brdWarn != null)
                {
                    bool hasWarn = !string.IsNullOrWhiteSpace(topic.WarningBody);
                    brdWarn.Visibility = hasWarn ? Visibility.Visible : Visibility.Collapsed;
                    if (lblWarnT != null) lblWarnT.Text = topic.WarningTitle ?? "";
                    if (lblWarnB != null) lblWarnB.Text = topic.WarningBody ?? "";
                }
                foreach (var pair in navButtons)
                {
                    bool active = string.Equals(pair.Item1, topic.Key, StringComparison.OrdinalIgnoreCase);
                    pair.Item2.Background = HexBrush(active ? accBg : bgSec);
                    pair.Item2.Foreground = HexBrush(active ? accFg : fgPri);
                    pair.Item2.BorderBrush = HexBrush(active ? accBd : bdCard);
                    pair.Item2.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
                }
            };

            var navItems = new Tuple<string, string>[]
            {
                Tuple.Create("Main", en ? "💡 Overview" : "💡 Général"),
                Tuple.Create("Graphique", en ? "📊 Charts 3D" : "📊 Graphiques"),
                Tuple.Create("Details", en ? "📋 Analysis" : "📋 Analyses"),
                Tuple.Create("Proprietaires", en ? "👤 Owners" : "👤 Propriétaires"),
                Tuple.Create("Anomalies", en ? "⚠️ Anomalies & Paths" : "⚠️ Anomalies & Chemins"),
                Tuple.Create("Comparaison", en ? "⚖️ Diff & Duplicates" : "⚖️ Diff & Doublons"),
                Tuple.Create("Cout", en ? "💶 Costs" : "💶 Coûts"),
                Tuple.Create("Archivage", en ? "📦 Archiving" : "📦 Archivage"),
                Tuple.Create("ExportsIA", en ? "📤 Exports & AI (.docx)" : "📤 Exports & IA (.docx)"),
                Tuple.Create("AiRisk", en ? "🛡️ AI Clause" : "🛡️ Clause IA")
            };

            if (navPanel != null)
            {
                foreach (var item in navItems)
                {
                    string capKey = item.Item1;
                    var btn = new Button
                    {
                        Content = item.Item2,
                        Height = 26,
                        Padding = new Thickness(9, 0, 9, 0),
                        Margin = new Thickness(0, 0, 5, 4),
                        FontSize = 11.5,
                        Background = HexBrush(bgSec),
                        Foreground = HexBrush(fgPri),
                        BorderBrush = HexBrush(bdCard),
                        Cursor = System.Windows.Input.Cursors.Hand
                    };
                    btn.Click += delegate { renderTopic(capKey); };
                    navPanel.Children.Add(btn);
                    navButtons.Add(Tuple.Create(capKey, btn));
                }
            }

            renderTopic(topicKey);
            return dlg;
        }
    }
}
