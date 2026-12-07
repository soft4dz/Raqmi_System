using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Checklists;
namespace RaqmiSystem.Infrastructure.Checklists;

public sealed class ChecklistTemplateConfiguration : IEntityTypeConfiguration<ChecklistTemplate>
{
    public void Configure(EntityTypeBuilder<ChecklistTemplate> b) { b.ToTable("checklist_templates", "control"); b.HasKey(x => x.Id); b.Property(x => x.HotelUnitCode).HasMaxLength(40).IsRequired(); b.Property(x => x.Name).HasMaxLength(160).IsRequired(); b.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade); }
}
public sealed class ChecklistTemplateItemConfiguration : IEntityTypeConfiguration<ChecklistTemplateItem>
{
    public void Configure(EntityTypeBuilder<ChecklistTemplateItem> b) { b.ToTable("checklist_template_items", "control"); b.HasKey(x => x.Id); b.Property(x => x.Label).HasMaxLength(300).IsRequired(); b.HasIndex(x => new { x.TemplateId, x.Position }).IsUnique(); }
}
public sealed class ChecklistRunConfiguration : IEntityTypeConfiguration<ChecklistRun>
{
    public void Configure(EntityTypeBuilder<ChecklistRun> b) { b.ToTable("checklist_runs", "control"); b.HasKey(x => x.Id); b.Property(x => x.HotelUnitCode).HasMaxLength(40).IsRequired(); b.Property(x => x.Name).HasMaxLength(160).IsRequired(); b.Property(x => x.Location).HasMaxLength(160).IsRequired(); b.Property(x => x.Revision).IsConcurrencyToken(); b.HasIndex(x => x.HotelUnitCode); b.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade); b.HasOne<ChecklistTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict); }
}
public sealed class ChecklistRunAnswerConfiguration : IEntityTypeConfiguration<ChecklistRunAnswer>
{
    public void Configure(EntityTypeBuilder<ChecklistRunAnswer> b) { b.ToTable("checklist_run_answers", "control"); b.HasKey(x => x.Id); b.Property(x => x.Label).HasMaxLength(300).IsRequired(); b.Property(x => x.Observation).HasMaxLength(2000); b.Property(x => x.Resolution).HasMaxLength(2000); b.Property(x => x.ResolvedBy).HasMaxLength(160); b.HasIndex(x => new { x.RunId, x.Position }).IsUnique(); }
}
