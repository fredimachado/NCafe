using Microsoft.AspNetCore.SignalR;

namespace NCafe.Barista.Api.Hubs;

public class OrderHub : Hub<IOrderHubClient>
{
}
