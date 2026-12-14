using Avalonia;
using Avalonia.Controls;
using NEOS.Core.Models;

namespace NEOS.App.Shell;

/// <summary>Basisklasse aller Navigationsmodule.</summary>
public abstract class ModuleView : UserControl
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    protected bool IsBuilt { get; private set; }
    protected bool IsActive { get; private set; }
    private bool _dirty;

    /// <summary>Wird beim Anzeigen des Moduls aufgerufen.</summary>
    public async Task Show()
    {
        IsActive = true;
        if (!IsBuilt) { IsBuilt = true; Build(); await Reload(); }
        else if (_dirty) { _dirty = false; await Reload(); }
    }

    public void Hide() => IsActive = false;

    protected abstract void Build();
    public abstract Task Reload();

    /// <summary>Änderungen anderer Benutzer bzw. eigener Speichervorgänge: sichtbares Modul neu laden, verdeckte vormerken.</summary>
    public virtual void OnDataChanged(IReadOnlyList<ChangeInfo> changes)
    {
        if (!IsBuilt) return;
        if (!Affects(changes)) return;
        if (IsActive) _ = Reload(); else _dirty = true;
    }

    protected virtual bool Affects(IReadOnlyList<ChangeInfo> changes) => true;

    public virtual void OnMasterDataChanged()
    {
        if (!IsBuilt) return;
        if (IsActive) _ = Reload(); else _dirty = true;
    }

    public virtual void OnNew() { }
    public virtual void OnPrint() { }
    public virtual void FocusSearch() { }
    public virtual void OnNavigateDate(DateOnly date) { }
}
