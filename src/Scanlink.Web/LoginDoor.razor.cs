using Microsoft.AspNetCore.Components;

namespace Scanlink.Web;

public partial class LoginDoor : ComponentBase
{
    private string login = "";
    private string password = "";
    private string? message;
    private bool busy;

    [Inject]
    private DoorClient Door { get; set; } = default!;

    [Parameter]
    public EventCallback OnEntered { get; set; }

    [Parameter]
    public EventCallback OnRegister { get; set; }

    private async Task Submit()
    {
        busy = true;
        message = null;
        var result = await Door.SignIn(login, password);
        busy = false;
        message = result switch
        {
            DoorResult.Ok => null,
            DoorResult.Unconfigured => "Вход ещё не настроен.",
            DoorResult.Offline => "Нет связи с дверью.",
            _ => "Неверный логин или пароль.",
        };
        if (result == DoorResult.Ok)
            await OnEntered.InvokeAsync();
    }
}
