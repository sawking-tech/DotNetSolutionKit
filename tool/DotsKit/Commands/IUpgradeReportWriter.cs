using DotsKit.Core.Planning;
using DotsKit.Io;

namespace DotsKit.Commands;

/// <summary>Writes the post-upgrade summary report beside the manifest.</summary>
internal interface IUpgradeReportWriter
{
    string? Write(Plan plan, WriteResult written, ProcessResult? build);
}

internal sealed class FileSystemUpgradeReportWriter(TimeProvider? time = null) : IUpgradeReportWriter
{
    public string? Write(Plan plan, WriteResult written, ProcessResult? build) =>
        UpgradeReport.Write(plan, written, build, time);
}
