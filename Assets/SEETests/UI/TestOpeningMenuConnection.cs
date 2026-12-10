using NUnit.Framework;
using SEE.Tools.OpenTelemetry;

/// <summary>
/// User interface components and their tests.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Tests connection validation without a running network manager or persisted user settings.
    /// </summary>
    internal class TestOpeningMenuConnection
    {
        /// <summary>
        /// Accepts nonzero UDP ports for joining.
        /// </summary>
        /// <param name="port">A valid port.</param>
        [TestCase("1")]
        [TestCase("7777")]
        [TestCase("65535")]
        public void AcceptsValidPort(string port)
        {
            OpeningMenuConnection connection = new()
            {
                Port = port
            };
            Assert.That(connection.TryValidate(out string error), Is.True);
            Assert.That(error, Is.Empty);
        }

        /// <summary>
        /// Allows automatic port allocation only when hosting and rejects it for joining.
        /// </summary>
        [Test]
        public void PortZeroIsReservedForHosting()
        {
            OpeningMenuConnection connection = new() { Port = "0" };
            Assert.That(connection.TryValidate(out string hostError, host: true), Is.True);
            Assert.That(hostError, Is.Empty);
            Assert.That(connection.TryValidate(out string clientError), Is.False);
            Assert.That(clientError, Does.Contain("1 and 65535"));
        }

        /// <summary>
        /// Rejects malformed and out-of-range ports before settings can be changed.
        /// </summary>
        /// <param name="port">An invalid port.</param>
        [TestCase(null)]
        [TestCase("")]
        [TestCase("-1")]
        [TestCase("65536")]
        [TestCase("2.5")]
        [TestCase("abc")]
        public void RejectsInvalidPort(string port)
        {
            OpeningMenuConnection connection = new()
            {
                Port = port
            };
            Assert.That(connection.TryValidate(out string error), Is.False);
            Assert.That(error, Does.Contain("port"));
        }

        /// <summary>
        /// Accepts both numeric address families supported by the transport.
        /// </summary>
        /// <param name="address">A numeric server address.</param>
        [TestCase("127.0.0.1")]
        [TestCase(" ::1 ")]
        [TestCase("2001:db8::1")]
        public void AcceptsNumericAddress(string address)
        {
            OpeningMenuConnection connection = new()
            {
                ServerAddress = address
            };
            Assert.That(connection.TryValidate(out string error), Is.True);
            Assert.That(error, Is.Empty);
        }

        /// <summary>
        /// Rejects malformed numeric addresses, scoped IPv6 addresses, and unsupported hostnames.
        /// </summary>
        /// <param name="address">An invalid server address.</param>
        [TestCase(null)]
        [TestCase("")]
        [TestCase("localhost")]
        [TestCase("127.0.0")]
        [TestCase("256.0.0.1")]
        [TestCase("+1.0.0.1")]
        [TestCase("1.0.0.1.2")]
        [TestCase("2001:db8:::1")]
        [TestCase("fe80::1%3")]
        public void RejectsInvalidAddress(string address)
        {
            OpeningMenuConnection connection = new()
            {
                ServerAddress = address
            };
            Assert.That(connection.TryValidate(out string error), Is.False);
            Assert.That(error, Does.Contain("address"));
        }

        /// <summary>
        /// Uses the configured listener when hosting, even if the Join draft contains an invalid address.
        /// </summary>
        [Test]
        public void HostIgnoresJoinAddress()
        {
            OpeningMenuConnection connection = new()
            {
                ServerAddress = "invalid join address"
            };
            Assert.That(connection.TryValidate(out string error, host: true), Is.True);
            Assert.That(error, Is.Empty);
        }

        /// <summary>
        /// Checks that validation still rejects an invalid port for a host.
        /// </summary>
        [Test]
        public void HostRequiresValidPort()
        {
            OpeningMenuConnection connection = new()
            {
                ServerAddress = "invalid join address",
                Port = "65536"
            };
            Assert.That(connection.TryValidate(out string error, host: true), Is.False);
            Assert.That(error, Does.Contain("port"));
        }

        /// <summary>
        /// Preserves the optional backend configuration supported by the original settings dialog.
        /// </summary>
        [Test]
        public void AllowsEmptyBackend()
        {
            OpeningMenuConnection connection = new()
            {
                BackendAPI = string.Empty
            };
            Assert.That(connection.TryValidate(out _), Is.True);
        }

        /// <summary>
        /// Rejects backend URLs to which an API route cannot be appended.
        /// </summary>
        /// <param name="endpoint">An invalid endpoint.</param>
        [TestCase("ftp://example.org/api/")]
        [TestCase("api/v1/")]
        [TestCase("https://example.org/api?query=value")]
        [TestCase("https://example.org/api#fragment")]
        public void RejectsInvalidBackend(string endpoint)
        {
            OpeningMenuConnection connection = new()
            {
                BackendAPI = endpoint
            };
            Assert.That(connection.TryValidate(out string error), Is.False);
            Assert.That(error, Does.Contain("backend"));
        }

        /// <summary>
        /// Requires a valid telemetry endpoint only when remote telemetry is enabled.
        /// </summary>
        /// <param name="mode">The telemetry mode.</param>
        /// <param name="valid">Whether an empty endpoint should be accepted.</param>
        [TestCase(TelemetryMode.Disabled, true)]
        [TestCase(TelemetryMode.Local, true)]
        [TestCase(TelemetryMode.Remote, false)]
        public void RequiresEndpointOnlyForRemoteTelemetry(TelemetryMode mode, bool valid)
        {
            OpeningMenuConnection connection = new()
            {
                TelemetryMode = mode,
                TelemetryURL = string.Empty
            };
            Assert.That(connection.TryValidate(out _), Is.EqualTo(valid));
        }

        /// <summary>
        /// Accepts a remote HTTP telemetry endpoint.
        /// </summary>
        [Test]
        public void AcceptsRemoteTelemetryEndpoint()
        {
            OpeningMenuConnection connection = new()
            {
                TelemetryMode = TelemetryMode.Remote,
                TelemetryURL = "https://example.org/v1/traces"
            };
            Assert.That(connection.TryValidate(out _), Is.True);
        }

        /// <summary>
        /// Rejects an unsupported telemetry enum value rather than applying it.
        /// </summary>
        [Test]
        public void RejectsInvalidTelemetryMode()
        {
            OpeningMenuConnection connection = new()
            {
                TelemetryMode = (TelemetryMode)99
            };
            Assert.That(connection.TryValidate(out _), Is.False);
        }
    }
}
