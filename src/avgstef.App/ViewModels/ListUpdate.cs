using System.Collections.ObjectModel;

namespace avgstef.App.ViewModels;

/// <summary>Brings a shown list up to date and leaves every entry alone that is still the same.</summary>
public static class ListUpdate
{
    /// <param name="key">What makes two entries the same one.</param>
    /// <param name="same">True when nothing about the entry changed; otherwise the new one takes its place.</param>
    public static void Apply<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted, Func<T, object> key, Func<T, T, bool> same)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(same);
        var keys = wanted.Select(key).ToHashSet();
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            if (!keys.Contains(key(shown[i])))
            {
                shown.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < shown.Count && !Equals(key(shown[at]), key(wanted[i])))
            {
                at++;
            }

            if (at == shown.Count)
            {
                shown.Insert(i, wanted[i]);
                continue;
            }

            if (at != i)
            {
                shown.Move(at, i);
            }

            if (!same(shown[i], wanted[i]))
            {
                shown[i] = wanted[i];
            }
        }
    }
}
