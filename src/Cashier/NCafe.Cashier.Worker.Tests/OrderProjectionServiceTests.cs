using FakeItEasy;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Worker.Projections;
using NCafe.Core.Projections;

namespace NCafe.Cashier.Worker.Tests;

public class OrderProjectionServiceTests
{
    [Fact]
    public void Construction_RegistersTheOrderProjection()
    {
        var projection = A.Fake<IProjectionService<Order>>();

        using var service = new OrderProjectionService(projection);

        // OrderPlaced is internal to the domain, so inspect the generic argument of the recorded call.
        A.CallTo(projection).Where(call => call.Method.Name == nameof(IProjectionService<Order>.OnCreate)
            && call.Method.GetGenericArguments().Single().FullName == "NCafe.Cashier.Domain.Events.OrderPlaced")
            .MustHaveHappenedOnceExactly();
    }
}
