using Avalonia.Data.Converters;

namespace RetroMania.App.ViewModels;

public static class BigScreenConverters
{
    public static readonly IValueConverter FavouriteLabel =
        new FuncValueConverter<bool, string>(fav => fav ? "Unfavourite" : "Favourite");
}
