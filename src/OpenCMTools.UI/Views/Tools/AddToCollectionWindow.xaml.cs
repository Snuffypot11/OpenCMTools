using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using OpenCMTools.Core.Interfaces;
using OpenCMTools.Core.Models;
using OpenCMTools.Core.Settings;
using OpenCMTools.UI.Controls;
using OpenCMTools.UI.Themes;

namespace OpenCMTools.UI.Views.Tools
{
    public partial class AddToCollectionWindow : Window
    {
        private readonly IReadOnlyList<TargetDevice> _devices;
        private readonly ISmsProviderClient _smsClient;
        private readonly string _smsServer;
        private readonly string _siteCode;
        private readonly OpenCMToolsSettings _settings;

        private SmsCollectionTreeSnapshot _tree = new SmsCollectionTreeSnapshot();
        private SmsCollectionFolderNode _selectedFolder = new SmsCollectionFolderNode { ContainerNodeId = 0, Name = "Root", FullPath = "Root" };

        public AddToCollectionWindow(IReadOnlyList<TargetDevice> devices, ISmsProviderClient smsClient, string smsServer, string siteCode, OpenCMToolsSettings settings)
        {
            InitializeComponent();
            _devices = devices;
            _smsClient = smsClient;
            _smsServer = smsServer;
            _siteCode = siteCode;
            _settings = settings;
            ThemeManager.ApplyTheme(this, settings.Theme);
            HeaderText.Text = $"Select a target Device Collection for {_devices.Count} device(s):";
            Loaded += async (_, __) => await LoadCollectionsAsync();
        }

        private async Task LoadCollectionsAsync(string? selectCollectionId = null)
        {
            RefreshButton.IsEnabled = false;
            NewCollectionButton.IsEnabled = false;
            StatusText.Text = "Loading Device Collections and folders...";

            try
            {
                _tree = await _smsClient.GetDeviceCollectionTreeAsync(_smsServer, _siteCode);
                BuildFolderTree(_selectedFolder.ContainerNodeId);
                ApplyFilter(selectCollectionId);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to load Device Collections: {ex.Message}", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText.Text = $"Error: {ex.Message}";
            }
            finally
            {
                RefreshButton.IsEnabled = true;
                NewCollectionButton.IsEnabled = true;
            }
        }

        private void BuildFolderTree(int previouslySelectedFolderId)
        {
            FolderTree.Items.Clear();
            TreeViewItem? toSelect = null;

            TreeViewItem BuildNode(SmsCollectionFolderNode folder)
            {
                var header = new StackPanel { Orientation = Orientation.Horizontal };
                header.Children.Add(new VectorIcon
                {
                    IconKey = "ToolFolderShare",
                    Width = 15,
                    Height = 15,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                header.Children.Add(new TextBlock
                {
                    Text = folder.Name,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var item = new TreeViewItem
                {
                    Header = header,
                    Tag = folder,
                    IsExpanded = folder.ContainerNodeId == 0
                };

                if (folder.ContainerNodeId == previouslySelectedFolderId)
                {
                    toSelect = item;
                }

                foreach (var child in folder.Children)
                {
                    item.Items.Add(BuildNode(child));
                }

                return item;
            }

            var rootItem = BuildNode(_tree.RootFolder);
            FolderTree.Items.Add(rootItem);

            var selectItem = toSelect ?? rootItem;
            selectItem.IsSelected = true;
            if (selectItem.Tag is SmsCollectionFolderNode selectedNode)
            {
                _selectedFolder = selectedNode;
            }
        }

        private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is TreeViewItem tvi && tvi.Tag is SmsCollectionFolderNode folder)
            {
                _selectedFolder = folder;
                ApplyFilter();
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
        private void FilterOption_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) ApplyFilter(); }
        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadCollectionsAsync();

        private void ApplyFilter(string? selectCollectionId = null)
        {
            var term = SearchBox.Text?.Trim() ?? string.Empty;
            bool showAll = ShowAllFoldersCheck.IsChecked == true || !string.IsNullOrEmpty(term);

            IEnumerable<SmsCollectionSummary> query = _tree.Collections;
            if (!showAll)
            {
                query = query.Where(c => c.ContainerNodeId == _selectedFolder.ContainerNodeId);
            }

            if (!string.IsNullOrEmpty(term))
            {
                query = query.Where(c =>
                    c.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.CollectionId.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.FolderPath.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var list = query.ToList();
            CollectionsGrid.ItemsSource = list;

            if (!string.IsNullOrWhiteSpace(selectCollectionId))
            {
                var match = list.FirstOrDefault(c => string.Equals(c.CollectionId, selectCollectionId, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    CollectionsGrid.SelectedItem = match;
                    CollectionsGrid.ScrollIntoView(match);
                }
            }

            StatusText.Text = showAll
                ? $"Showing {list.Count} of {_tree.Collections.Count} collection(s) (all folders)"
                : $"Folder '{_selectedFolder.FullPath}': {list.Count} collection(s)";
        }

        private async void NewCollection_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new CreateCollectionDialog(_tree.Collections, _selectedFolder.FullPath, _settings)
            {
                Owner = this
            };

            if (dlg.ShowDialog() != true) return;

            NewCollectionButton.IsEnabled = false;
            AddButton.IsEnabled = false;
            StatusText.Text = $"Creating collection '{dlg.CollectionName}'...";

            try
            {
                var created = await _smsClient.CreateDeviceCollectionAsync(
                    _smsServer,
                    _siteCode,
                    dlg.CollectionName,
                    dlg.LimitingCollectionId,
                    dlg.Comment,
                    _selectedFolder.ContainerNodeId);

                await LoadCollectionsAsync(created.CollectionId);
                StatusText.Text = $"Created collection '{created.Name}' ({created.CollectionId}).";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to create Device Collection: {ex.Message}", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText.Text = $"Create failed: {ex.Message}";
            }
            finally
            {
                NewCollectionButton.IsEnabled = true;
                AddButton.IsEnabled = true;
            }
        }

        private async void Add_Click(object sender, RoutedEventArgs e)
        {
            if (!(CollectionsGrid.SelectedItem is SmsCollectionSummary selected))
            {
                MessageBox.Show(this, "Select a target collection first.", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            AddButton.IsEnabled = false;
            NewCollectionButton.IsEnabled = false;
            try
            {
                await _smsClient.AddDevicesToCollectionAsync(_smsServer, _siteCode, selected.CollectionId, _devices);
                MessageBox.Show(this, $"Added {_devices.Count} device(s) to '{selected.Name}' ({selected.CollectionId}).", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Failed to add device(s): {ex.Message}", "OpenCMTools", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                AddButton.IsEnabled = true;
                NewCollectionButton.IsEnabled = true;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}
