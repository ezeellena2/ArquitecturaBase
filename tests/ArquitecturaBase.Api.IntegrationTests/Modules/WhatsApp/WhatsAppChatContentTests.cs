using System.Text;
using System.Xml.Linq;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppChatContentTests
{
    private const string SealedBefore = "CfDJ8AAAAHAAAAAAAAAAAAAAAAeFcTBEgDZb7ps8yxpD74avgpV+Q/KIsu9q+2UtuK8I/23Lb3qRt9+iCK8XFKblth93a38yS1OIHAb80MNcDj1+GViPJbauDpTEfJzi3hbdMdwCpa7w4MwksTR3VdbYo0g=";

    // AB-352: a text of the chat sealed with a fixed test key. With another purpose, what is saved reads as empty and without an error.
    [Fact]
    public void Chat_content_sealed_before_still_opens()
    {
        using var services = Services();
        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(WhatsAppChatContent.Purpose);
        Assert.Equal("Contenido ficticio: ñandú", Encoding.UTF8.GetString(protector.Unprotect(Convert.FromBase64String(SealedBefore))));
    }

    // The application name of the installations, with a key ring that lives only here.
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDataProtection().SetApplicationName("ArquitecturaBase").DisableAutomaticKeyGeneration();
        services.Configure<KeyManagementOptions>(options => options.XmlRepository = new FixedKeyRing());
        return services.BuildServiceProvider();
    }

    private sealed class FixedKeyRing : IXmlRepository
    {
        // A key of zeros that never expires, in the format Data Protection stores.
        private static readonly string Key = $"""
            <key id="70000000-0000-0000-0000-000000000007" version="1">
              <creationDate>2026-01-01T00:00:00Z</creationDate>
              <activationDate>2026-01-01T00:00:00Z</activationDate>
              <expirationDate>9999-01-01T00:00:00Z</expirationDate>
              <descriptor deserializerType="Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel.AuthenticatedEncryptorDescriptorDeserializer, Microsoft.AspNetCore.DataProtection">
                <descriptor>
                  <encryption algorithm="AES_256_CBC" />
                  <validation algorithm="HMACSHA256" />
                  <masterKey><value>{Convert.ToBase64String(new byte[64])}</value></masterKey>
                </descriptor>
              </descriptor>
            </key>
            """;

        public IReadOnlyCollection<XElement> GetAllElements() => [XElement.Parse(Key)];
        public void StoreElement(XElement element, string friendlyName) => throw new NotSupportedException();
    }
}
