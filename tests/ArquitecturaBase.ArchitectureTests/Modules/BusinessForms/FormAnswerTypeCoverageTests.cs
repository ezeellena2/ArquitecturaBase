using System.Collections;
using System.Reflection;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

/// <summary>ADR 0037: every type of question has exactly one handler in the registry.</summary>
public sealed class FormAnswerTypeCoverageTests
{
    [Fact]
    public void Every_type_of_question_has_one_handler()
    {
        var application = typeof(IFormCatalogReader).Assembly;
        var index = application.GetType("ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes.FormAnswerTypeIndex", throwOnError: true)!;
        var all = (IEnumerable)index.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var port = application.GetType("ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes.IFormAnswerType", throwOnError: true)!;

        var registered = all.Cast<object>().Select(type => (FormQuestionType)port.GetProperty("QuestionType")!.GetValue(type)!).Order().ToArray();
        var written = application.GetTypes().Count(type => !type.IsAbstract && port.IsAssignableFrom(type));

        Assert.Equal(Enum.GetValues<FormQuestionType>().Order(), registered);
        // A handler that was written and left out of the registry fails here.
        Assert.Equal(registered.Length, written);
    }
}
