using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ReportChecker.DataAccess.Entities;
using ReportChecker.Models;

namespace ReportChecker.DataAccess.Configurations;

public class LlmModelConfiguration : IEntityTypeConfiguration<LlmModelEntity>
{
    public void Configure(EntityTypeBuilder<LlmModelEntity> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id).IsRequired();
        builder.Property(e => e.DisplayName).IsRequired();
        builder.Property(e => e.ModelKey).IsRequired();
        builder.Property(e => e.InputPriceRubPerMillion).HasPrecision(18, 6);
        builder.Property(e => e.OutputPriceRubPerMillion).HasPrecision(18, 6);
        // Устаревшие коэффициенты: только для отката образа API до фазы 3.
        builder.Property(e => e.InputCoefficient).IsRequired();
        builder.Property(e => e.OutputCoefficient).IsRequired();
        builder.Property(e => e.DefaultReasoningLevel).HasDefaultValue(LlmReasoningEffort.Default);
        builder.Property(e => e.IsRecommended).HasDefaultValue(false);
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.DeletedAt);

        builder.HasMany(e => e.Reports)
            .WithOne(e => e.LlmModel)
            .HasForeignKey(e => e.LlmModelId);
        builder.HasMany(e => e.Usages)
            .WithOne(e => e.Model)
            .HasForeignKey(e => e.ModelId);
    }
}
