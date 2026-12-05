using Coral.Dto.EncodingModels;
using Coral.Encoders.EncodingModels;

namespace Coral.Encoders;

/// <summary>
/// One tool that produces one OutputFormat on some platforms (see EncoderFrontendAttribute).
/// The transcoder service picks the encoder through the factory, decides the output paths,
/// and runs the commands the encoder builds.
/// </summary>
public interface IEncoder
{
    public string ExecutableName { get; }

    /// <summary>The file extension of single-file output, without the dot.</summary>
    string FileExtension(TranscodingJobRequest request);

    bool EnsureEncoderExists();

    /// <summary>Sets the job's commands so they write job.Request's output to job.OutputDirectory/job.OutputFile.</summary>
    void ConfigureCommands(TranscodingJob job);
}
