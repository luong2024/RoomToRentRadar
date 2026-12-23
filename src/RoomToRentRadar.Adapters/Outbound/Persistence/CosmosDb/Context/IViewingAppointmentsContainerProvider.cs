using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Isolated container accessor for US16 viewing appointments so existing ICosmosDbContext
/// test doubles in other features remain untouched.
/// </summary>
public interface IViewingAppointmentsContainerProvider
{
    ICosmosContainer<ViewingAppointmentDocument> ViewingAppointments { get; }
}
