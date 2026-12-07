using RaqmiSystem.Domain.Common;
using RaqmiSystem.Domain.Organization;
namespace RaqmiSystem.Domain.Checklists;

public sealed class ChecklistTemplate : AuditableEntity
{
    private ChecklistTemplate() { }
    public ChecklistTemplate(string hotelUnitCode, string name, IEnumerable<(string Label, bool Required)> items)
    {
        HotelUnitCode = HotelUnit.NormalizeCode(hotelUnitCode);
        Name = CheckText.Required(name, 160);
        Items = items.Select((x, i) => new ChecklistTemplateItem(Id, i, x.Label, x.Required)).ToList();
        if (Items.Count is < 1 or > 100) throw new ArgumentException("Un modèle doit contenir entre 1 et 100 points.");
    }
    public string HotelUnitCode { get; private set; } = "";
    public string Name { get; private set; } = "";
    public List<ChecklistTemplateItem> Items { get; private set; } = [];
}
public sealed class ChecklistTemplateItem
{
    private ChecklistTemplateItem() { }
    public ChecklistTemplateItem(Guid templateId, int position, string label, bool required)
    { TemplateId = templateId; Position = position; Label = CheckText.Required(label, 300); Required = required; }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TemplateId { get; private set; }
    public int Position { get; private set; }
    public string Label { get; private set; } = "";
    public bool Required { get; private set; }
}
public enum ChecklistAnswer { Conforme = 1, NonConforme = 2, NonApplicable = 3 }
public sealed class ChecklistRun : AuditableEntity
{
    private ChecklistRun() { }
    public ChecklistRun(ChecklistTemplate template, string location)
    {
        TemplateId = template.Id; HotelUnitCode = template.HotelUnitCode; Name = template.Name;
        Location = CheckText.Required(location, 160);
        Answers = template.Items.OrderBy(x => x.Position).Select(x => new ChecklistRunAnswer(Id, x)).ToList();
    }
    public Guid TemplateId { get; private set; }
    public string HotelUnitCode { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Location { get; private set; } = "";
    public DateTimeOffset? CompletedAt { get; private set; }
    public Guid Revision { get; private set; } = Guid.NewGuid();
    public List<ChecklistRunAnswer> Answers { get; private set; } = [];
    public void Answer(Guid answerId, ChecklistAnswer answer, string? observation)
    {
        if (CompletedAt.HasValue) throw new InvalidOperationException("Ce contrôle est clôturé.");
        Find(answerId).SetAnswer(answer, observation); Revision = Guid.NewGuid();
    }
    public void Complete()
    {
        if (CompletedAt.HasValue) throw new InvalidOperationException("Ce contrôle est déjà clôturé.");
        if (Answers.Any(x => x.Required && x.Answer == null)) throw new InvalidOperationException("Répondez à tous les points obligatoires.");
        CompletedAt = DateTimeOffset.UtcNow; Revision = Guid.NewGuid();
    }
    public void Resolve(Guid answerId, string resolution, string actor)
    { Find(answerId).Resolve(resolution, actor); Revision = Guid.NewGuid(); }
    private ChecklistRunAnswer Find(Guid id) => Answers.SingleOrDefault(x => x.Id == id) ?? throw new ArgumentException("Point de contrôle introuvable.");
}
public sealed class ChecklistRunAnswer
{
    private ChecklistRunAnswer() { }
    public ChecklistRunAnswer(Guid runId, ChecklistTemplateItem item)
    { RunId = runId; Position = item.Position; Label = item.Label; Required = item.Required; }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid RunId { get; private set; }
    public int Position { get; private set; }
    public string Label { get; private set; } = "";
    public bool Required { get; private set; }
    public ChecklistAnswer? Answer { get; private set; }
    public string? Observation { get; private set; }
    public string? Resolution { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string? ResolvedBy { get; private set; }
    internal void SetAnswer(ChecklistAnswer answer, string? observation)
    {
        if (!Enum.IsDefined(answer)) throw new ArgumentException("Réponse inconnue.");
        if (ResolvedAt.HasValue) throw new InvalidOperationException("Un écart résolu ne peut plus être modifié.");
        var note = CheckText.Optional(observation, 2000);
        if (answer is ChecklistAnswer.NonConforme or ChecklistAnswer.NonApplicable && note == null)
            throw new ArgumentException("Une observation est obligatoire pour une non-conformité ou un point non applicable.");
        if (Answer == ChecklistAnswer.NonConforme && answer != ChecklistAnswer.NonConforme)
            throw new InvalidOperationException("Résolvez l’écart pour conserver sa trace.");
        Answer = answer; Observation = note;
    }
    internal void Resolve(string resolution, string actor)
    {
        if (Answer != ChecklistAnswer.NonConforme || ResolvedAt.HasValue) throw new InvalidOperationException("Aucun écart ouvert sur ce point.");
        Resolution = CheckText.Required(resolution, 2000); ResolvedBy = CheckText.Required(actor, 160); ResolvedAt = DateTimeOffset.UtcNow;
    }
}
internal static class CheckText
{
    internal static string Required(string? value, int max) => Optional(value, max) ?? throw new ArgumentException("Un champ obligatoire est vide.");
    internal static string? Optional(string? value, int max)
    { var text = value?.Trim(); if (text?.Length > max) throw new ArgumentException($"La valeur dépasse {max} caractères."); return string.IsNullOrEmpty(text) ? null : text; }
}
