using OpsBoard.Data.Model;

namespace OpsBoard.Data;

public static class IncidentTitleUpdate
{
    public static Task<int> SaveAsync(
        OpsBoardDbContext dbContext, Incident incident, string title, CancellationToken cancellationToken)
    {
        var titleEntry = dbContext.Entry(incident).Property(row => row.Title);
        titleEntry.CurrentValue = title;
        // Check the original version even if the request supplies the current title.
        titleEntry.IsModified = true;
        return dbContext.SaveChangesAsync(cancellationToken);
    }
}
