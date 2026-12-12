namespace Services.Exceptions;

/// <summary>
/// Товар с таким названием уже есть в каталоге.
/// Сравнение названий выполняется без учёта регистра.
/// </summary>
public sealed class DuplicateProductNameException : InvalidOperationException
{
    public DuplicateProductNameException(string productName)
        : base($"Товар с названием «{productName}» уже существует.")
    {
        ProductName = productName;
    }

    public string ProductName { get; }
}
