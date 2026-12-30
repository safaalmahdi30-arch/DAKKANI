using System.Globalization;
using System.Windows;
using Dakkani.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class PartyEditorWindow : Window
{
    private readonly bool _isCustomer;
    private readonly Guid? _editingId;
    private readonly ICurrentSession _session;

    public PartyEditorWindow(bool isCustomer, Guid? editingId = null, string? name = null, string? phone = null, string? address = null, string? notes = null)
    {
        InitializeComponent();
        _isCustomer = isCustomer;
        _editingId = editingId;
        _session = App.Services.GetRequiredService<ICurrentSession>();

        HeaderText.Text = editingId.HasValue
            ? (isCustomer ? "تعديل بيانات الزبون" : "تعديل بيانات المورد")
            : (isCustomer ? "إضافة زبون جديد" : "إضافة مورد جديد");

        if (editingId.HasValue)
        {
            OpeningLabel.Visibility = Visibility.Collapsed;
            OpeningBox.Visibility = Visibility.Collapsed;
            NameBox.Text = name;
            PhoneBox.Text = phone;
            AddressBox.Text = address;
            NotesBox.Text = notes;
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue) return;
        decimal.TryParse(OpeningBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var opening);

        SaveButton.IsEnabled = false;
        try
        {
            if (_isCustomer)
            {
                var svc = App.Services.GetRequiredService<ICustomerService>();
                var res = _editingId.HasValue
                    ? await svc.UpdateAsync(new PartyUpdateRequest(_session.CurrentStoreId.Value, _editingId.Value, NameBox.Text, PhoneBox.Text, AddressBox.Text, Notes: NotesBox.Text))
                    : await svc.CreateAsync(new PartyCreateRequest(_session.CurrentStoreId.Value, NameBox.Text, PhoneBox.Text, AddressBox.Text, opening, Notes: NotesBox.Text));
                if (!res.IsSuccess) { ErrorText.Text = res.ErrorMessage; ErrorText.Visibility = Visibility.Visible; return; }
            }
            else
            {
                var svc = App.Services.GetRequiredService<ISupplierService>();
                var res = _editingId.HasValue
                    ? await svc.UpdateAsync(new PartyUpdateRequest(_session.CurrentStoreId.Value, _editingId.Value, NameBox.Text, PhoneBox.Text, AddressBox.Text, Notes: NotesBox.Text))
                    : await svc.CreateAsync(new PartyCreateRequest(_session.CurrentStoreId.Value, NameBox.Text, PhoneBox.Text, AddressBox.Text, opening, Notes: NotesBox.Text));
                if (!res.IsSuccess) { ErrorText.Text = res.ErrorMessage; ErrorText.Visibility = Visibility.Visible; return; }
            }
            DialogResult = true;
            Close();
        }
        finally { SaveButton.IsEnabled = true; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
