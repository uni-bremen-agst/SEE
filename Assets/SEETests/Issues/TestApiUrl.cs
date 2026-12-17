using System;
using NUnit.Framework;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="ApiUrl"/>.
    /// </summary>
    internal class TestApiUrl
    {
        [Test]
        public void TestIsBelow()
        {
            Assert.IsTrue(ApiUrl.IsBelow("https://api.github.com/repositories/1/issues?page=2", "https://api.github.com"));
            Assert.IsTrue(ApiUrl.IsBelow("https://GitLab.example.org/api/v4/projects/1", "https://gitlab.example.org/api/v4"));
            Assert.IsTrue(ApiUrl.IsBelow("https://gitlab.example.org/api/v4/projects/1", "https://gitlab.example.org/api/v4/"));
        }

        [Test]
        public void TestIsNotBelow()
        {
            // Other host, also one that merely starts with the expected host name.
            Assert.IsFalse(ApiUrl.IsBelow("https://api.github.com.example.org/issues", "https://api.github.com"));
            // Other scheme or port.
            Assert.IsFalse(ApiUrl.IsBelow("http://api.github.com/issues", "https://api.github.com"));
            Assert.IsFalse(ApiUrl.IsBelow("https://api.github.com:8443/issues", "https://api.github.com"));
            // Path outside of the base path, also one that merely starts with it.
            Assert.IsFalse(ApiUrl.IsBelow("https://gitlab.example.org/api/v4x/projects", "https://gitlab.example.org/api/v4"));
            Assert.IsFalse(ApiUrl.IsBelow("https://gitlab.example.org/other", "https://gitlab.example.org/api/v4"));
            // Relative or malformed URLs.
            Assert.IsFalse(ApiUrl.IsBelow("/api/v4/projects", "https://gitlab.example.org/api/v4"));
            Assert.IsFalse(ApiUrl.IsBelow("not a url", "https://gitlab.example.org"));
        }

        [Test]
        public void TestNormalize()
        {
            Assert.AreEqual("https://gitlab.example.org", ApiUrl.Normalize(" https://gitlab.example.org// ", "url"));
            Assert.Throws<ArgumentException>(() => ApiUrl.Normalize("gitlab.example.org", "url"));
            Assert.Throws<ArgumentException>(() => ApiUrl.Normalize("file:///etc/passwd", "url"));
            Assert.Throws<ArgumentException>(() => ApiUrl.Normalize(null, "url"));
        }
    }
}
