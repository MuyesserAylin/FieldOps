using FieldOps.Api.Assignment;
using FieldOps.Api.Domain;

namespace FieldOps.Api.Tests.Assignment;

public class DecisionLabelsTests
{
    [Fact]
    public void Every_elimination_reason_has_a_turkish_label_that_is_not_the_raw_name()
    {
        foreach (var reason in Enum.GetValues<EliminationReason>())
        {
            var name = reason.ToString();
            var label = EliminationReasonLabels.Get(name);

            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.NotEqual(name, label);
        }
    }

    [Theory]
    [InlineData("MissingSkill", "İşin istediği becerisi yok")]
    [InlineData("NotOnShift", "Şu an vardiyada değil")]
    [InlineData("NotIdle", "Boşta değil")]
    [InlineData("StaleLocation", "Konum bilgisi eski")]
    [InlineData("TooFar", "Çok uzak")]
    public void Elimination_reason_labels_are_as_expected(string reason, string expected)
    {
        Assert.Equal(expected, EliminationReasonLabels.Get(reason));
    }

    [Fact]
    public void Unknown_reason_is_returned_as_is()
    {
        Assert.Equal("Whatever", EliminationReasonLabels.Get("Whatever"));
    }

    [Fact]
    public void Every_weight_set_has_a_turkish_label()
    {
        foreach (var weightSet in Enum.GetValues<WeightSet>())
        {
            var name = weightSet.ToString();
            Assert.NotEqual(name, WeightSetLabels.Get(name));
        }

        Assert.Equal("Acil (kritik ve yüksek işler)", WeightSetLabels.Get("Urgent"));
        Assert.Equal("Normal (orta ve düşük işler)", WeightSetLabels.Get("Normal"));
    }
}