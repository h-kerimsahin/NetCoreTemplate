using System.Text.RegularExpressions;

namespace NetCoreTemplate.Domain.Interfaces.Services;

/// <summary>Sunucunun ürettiği dosya adı: <c>{sahipId}_{rastgele}.uzantı</c>.</summary>
public static class StoredFileName
{
    public static string Create(string extension, Guid? ownerId) =>
        ownerId is { } owner ? $"{owner:N}_{Guid.NewGuid():N}{extension}" : $"{Guid.NewGuid():N}{extension}";

    /// <summary>
    /// Yalnızca yolun son parçasına bakar ve tam eşleşme ister; böylece "..", sorgu dizesi veya
    /// parça (#) ile başka bir dosyayı gösterip bu denetimi geçmek mümkün olmaz.
    /// </summary>
    public static bool IsOwnedBy(string? filePath, Guid userId)
    {
        if (string.IsNullOrEmpty(filePath) || filePath.IndexOfAny(['?', '#']) >= 0) return false;

        var name = filePath.Split('/', '\\')[^1];
        return Regex.IsMatch(name, $@"\A{userId:N}_[0-9a-f]{{32}}(\.[A-Za-z0-9]+)?\z");
    }
}
