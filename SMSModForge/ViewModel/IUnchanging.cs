using System.ComponentModel;

namespace SMSModForge.ViewModel;

/// <summary>
/// Something a window binds to that never changes, and says so (2.1.0). WPF listens to whatever it binds to: to an
/// object with INotifyPropertyChanged through a weak event, to any other through the property's own descriptor, in a
/// table that holds the object for as long as the editor runs. A <see cref="ConditionClip"/> held there kept its
/// record, the record its place, and the place its preview's pictures and the whole window. So: a type that is bound to,
/// is no <see cref="ObservableObject"/>, and refers to a view model or to something large is one of these.
/// </summary>
public interface IUnchanging : INotifyPropertyChanged
{
    event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged { add { } remove { } }
}
