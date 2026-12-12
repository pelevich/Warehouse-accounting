namespace App.Messages
{
    /// <summary>
    /// Пользователь выходит из аккаунта. Смена при этом остаётся открытой,
    /// поэтому экраны должны очистить незавершённые данные (чек, черновик прихода).
    /// </summary>
    public sealed record SignOutMessage();
}
