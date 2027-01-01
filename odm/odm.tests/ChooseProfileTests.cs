using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.views.SectionNVT;
using onvif.services;

namespace odm.tests
{
    /// <summary>Which of a camera's profiles a video source is opened with.</summary>
    [TestClass]
    public class ChooseProfileTests
    {
        static Profile Make(string token, string source, bool video)
        {
            return new Profile
            {
                token = token,
                videoSourceConfiguration = source == null ? null : new VideoSourceConfiguration { sourceToken = source },
                videoEncoderConfiguration = video ? new VideoEncoderConfiguration() : null
            };
        }

        static string Choose(string wanted, params Profile[] profiles)
        {
            var p = SourceView.ChooseProfile(profiles, "src", wanted);
            return p == null ? null : p.token;
        }

        [TestMethod]
        public void SkipsAProfileWithoutVideo()
        {
            Assert.AreEqual("main", Choose(null, Make("jpeg", "src", false), Make("main", "src", true), Make("sub", "src", true)));
        }

        [TestMethod]
        public void TakesTheFirstIfNoneHasVideo()
        {
            Assert.AreEqual("a", Choose(null, Make("a", "src", false), Make("b", "src", false)));
        }

        [TestMethod]
        public void KeepsTheOneThePersonChose()
        {
            Assert.AreEqual("jpeg", Choose("jpeg", Make("main", "src", true), Make("jpeg", "src", false)));
        }

        [TestMethod]
        public void IgnoresOtherSourcesAndBrokenProfiles()
        {
            Assert.AreEqual("main", Choose(null, null, Make("other", "src2", true), Make("none", null, true), Make("main", "src", true)));
            Assert.IsNull(Choose(null, Make("other", "src2", true)));
            Assert.IsNull(Choose("other", Make("other", "src2", true)));
        }
    }
}
