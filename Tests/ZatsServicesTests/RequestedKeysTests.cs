// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zats.Services;
using ZWave.BasicApplication;
using ZWave.BasicApplication.Devices;
using ZWave.Enums;
using ZWave.Layers;
using Assert = NUnit.Framework.Assert;
using DeviceOptions = ZWave.Enums.DeviceOptions;
using SecuritySchemes = Zats.Services.SecuritySchemes;

namespace ZatsServicesTests
{
    /// <summary>
    /// The keys an End Device Serial API requests in its S2 bootstrapping, on the chip and as the enabled Security Classes of
    /// its network view.
    /// </summary>
    [TestFixture]
    class RequestedKeysTests
    {
        private const byte ZWAVEPLUS_INFO = 0x5E;
        private const byte SECURITY_2 = 0x9F;
        private const byte VERSION = 0x86;
        private const byte SWITCH_BINARY = 0x25;

        private const byte GENERIC_SWITCH_BINARY = 0x10;

        private const byte KEY_S2_UNAUTHENTICATED = 0x01;
        private const byte KEY_S2_AUTHENTICATED = 0x02;
        private const byte KEY_S2_ACCESS = 0x04;
        private const byte KEY_S0 = 0x80;

        private static readonly byte[] ALL = { ZWAVEPLUS_INFO, SECURITY_2, VERSION, SWITCH_BINARY };
        private static readonly byte[] SECURE = { VERSION, SWITCH_BINARY };

        private static readonly SecuritySchemes[] WITHOUT_ACCESS =
        {
            SecuritySchemes.S2_AUTHENTICATED, SecuritySchemes.S2_UNAUTHENTICATED, SecuritySchemes.S0
        };

        private FakeSerialApiTransportLayer _chip;
        private DeviceManager _deviceManager;
        private Service _service;
        private ApplicationService _applicationService;
        private Alias _alias;

        [SetUp]
        public void SetUp()
        {
            _chip = new FakeSerialApiTransportLayer();
            _deviceManager = new DeviceManager(true, null, null, null, null);
            _deviceManager.BasicApplicationLayer = new BasicApplicationLayer(_deviceManager.SessionLayer, new BasicFrameLayer(), _chip);
            _service = new Service(_deviceManager);
            _applicationService = new ApplicationService(_deviceManager);
            _alias = new Alias(1);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (DeviceHostClient deviceHostClient in _deviceManager.Devices.Values)
            {
                deviceHostClient.SClient.Dispose();
            }
        }

        [Test]
        public void AddOrModifySecurity_EndDeviceWithoutChoice_RequestsAndEnablesEveryKeyOfTheSecurityVersions()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);
            endDevice.Network.IsEnabledS0 = false;
            endDevice.Network.IsEnabledS2_UNAUTHENTICATED = false;
            endDevice.Network.IsEnabledS2_AUTHENTICATED = false;
            endDevice.Network.IsEnabledS2_ACCESS = false;

            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0 | SecurityVersions.S2, false, SECURE);

            Assert.AreEqual(KEY_S0 | KEY_S2_ACCESS | KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
            Assert.IsTrue(endDevice.Network.IsEnabledS0);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void AddOrModifySecurity_EndDeviceAfterChoiceWithoutAccess_KeepsTheChoiceOnTheChipAndInTheView()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);
            Assert.IsTrue(_service.SetSecurityInclusionRequestedKeys(_alias, WITHOUT_ACCESS));

            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0 | SecurityVersions.S2, false, SECURE);

            Assert.AreEqual(KEY_S0 | KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
            Assert.IsTrue(endDevice.Network.IsEnabledS0);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void AddOrModifySecurity_EndDeviceAfterChoice_StaysWithinTheSecurityVersions()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);
            _service.SetSecurityInclusionRequestedKeys(_alias, WITHOUT_ACCESS);

            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0, false, SECURE);

            Assert.AreEqual(KEY_S0, GetLastRequestedKeysMask());
            Assert.IsTrue(endDevice.Network.IsEnabledS0);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void SetSecurityInclusionRequestedKeys_EndDevice_EnablesTheRequestedKeysInTheView()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);

            _service.SetSecurityInclusionRequestedKeys(_alias, new[] { SecuritySchemes.S2_ACCESS });

            Assert.AreEqual(KEY_S2_ACCESS, GetLastRequestedKeysMask());
            Assert.IsFalse(endDevice.Network.IsEnabledS0);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void SetSecurityInclusionRequestedKeys_IncludedEndDevice_KeepsTheKeysOfTheChipForTheOwnNode()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 5, securityKeysMask: KEY_S2_AUTHENTICATED);

            _service.SetSecurityInclusionRequestedKeys(_alias, new[] { SecuritySchemes.S2_ACCESS, SecuritySchemes.S2_AUTHENTICATED });

            CollectionAssert.AreEquivalent(new[] { ZWave.Enums.SecuritySchemes.S2_AUTHENTICATED }, endDevice.Network.GetSecuritySchemes());
        }

        [Test]
        public void EnableNetworkKey_EndDeviceDisablingAccess_SetsTheOtherKeysOnTheChipAndInTheView()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);

            _applicationService.EnableNetworkKey(_alias, SecuritySchemes.S2_ACCESS, false);

            Assert.AreEqual(KEY_S0 | KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
            Assert.IsTrue(endDevice.Network.IsEnabledS0);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void EnableNetworkKey_EndDeviceWithAListOfKeys_SetsThemOnTheChipAndInTheView()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 0, securityKeysMask: 0);

            _applicationService.EnableNetworkKey(_alias, new[] { SecuritySchemes.S2_UNAUTHENTICATED, SecuritySchemes.S0 });

            Assert.AreEqual(KEY_S0 | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
            Assert.IsTrue(endDevice.Network.IsEnabledS0);
            Assert.IsTrue(endDevice.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsFalse(endDevice.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void EnableNetworkKey_IncludedEndDevice_KeepsTheKeysOfTheChipForTheOwnNode()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 5, securityKeysMask: KEY_S2_AUTHENTICATED);

            _applicationService.EnableNetworkKey(_alias, SecuritySchemes.S2_ACCESS, false);

            CollectionAssert.AreEquivalent(new[] { ZWave.Enums.SecuritySchemes.S2_AUTHENTICATED }, endDevice.Network.GetSecuritySchemes());
        }

        [Test]
        public void EnableNetworkKey_EndDevice_IsNoChoiceForTheNextSecuritySetup()
        {
            AddEndDevice(nodeId: 0, securityKeysMask: 0);
            _applicationService.EnableNetworkKey(_alias, SecuritySchemes.S2_ACCESS, false);

            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0 | SecurityVersions.S2, false, SECURE);

            Assert.AreEqual(KEY_S0 | KEY_S2_ACCESS | KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
        }

        [Test]
        public void EnableNetworkKey_Controller_SendsNothingToTheChip()
        {
            Controller controller = AddController(nodeId: 1);
            _chip.ClearRequests();

            _applicationService.EnableNetworkKey(_alias, SecuritySchemes.S2_ACCESS, false);

            Assert.IsEmpty(_chip.GetRequests(FakeSerialApiTransportLayer.CMD_SECURITY_SETUP));
            Assert.IsFalse(controller.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void SoftReset_EndDeviceAfterChoiceWithoutAccess_SendsTheRequestedKeysAgain()
        {
            AddEndDevice(nodeId: 0, securityKeysMask: 0);
            _service.SetSecurityInclusionRequestedKeys(_alias, WITHOUT_ACCESS);
            _chip.ClearRequests();

            _service.SoftReset(_alias);

            Assert.AreEqual(KEY_S0 | KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED, GetLastRequestedKeysMask());
        }

        [Test]
        public void SetSecurityInclusionRequestedKeys_Controller_LeavesTheView()
        {
            Controller controller = AddController(nodeId: 1);

            _service.SetSecurityInclusionRequestedKeys(_alias, new[] { SecuritySchemes.S0 });

            Assert.IsTrue(controller.Network.IsEnabledS2_UNAUTHENTICATED);
            Assert.IsTrue(controller.Network.IsEnabledS2_AUTHENTICATED);
            Assert.IsTrue(controller.Network.IsEnabledS2_ACCESS);
        }

        [Test]
        public void SetSecurityInclusionRequestedKeys_Controller_KeepsNoChoice()
        {
            Controller controller = AddController(nodeId: 1);

            _service.SetSecurityInclusionRequestedKeys(_alias, new[] { SecuritySchemes.S0 });

            CollectionAssert.AreEquivalent(
                ZWave.Enums.SecuritySchemeSet.ALL,
                _deviceManager.GetSetupRequestedKeys(controller, SecurityVersions.S0 | SecurityVersions.S2));
        }

        [Test]
        public void SetNodeInformationByKeys_EndDeviceRequestingNoAccessGrantedAuthenticated_ThirdListHoldsTheSecurelySupportedCommandClasses()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 5, securityKeysMask: KEY_S2_AUTHENTICATED);
            _service.SetSecurityInclusionRequestedKeys(_alias, WITHOUT_ACCESS);
            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0 | SecurityVersions.S2, false, SECURE);
            _deviceManager.SetNodeInformation(endDevice, DeviceOptions.Listening, GENERIC_SWITCH_BINARY, 0x01, ALL, SECURE);

            _deviceManager.SetNodeInformationByKeys(endDevice, readOwnNode: true);

            CollectionAssert.AreEqual(SECURE, GetLastCommandClassLists()[2]);
        }

        [Test]
        public void SetNodeInformationByKeys_EndDeviceRequestingAccessGrantedAuthenticated_ThirdListIsEmpty()
        {
            EndDevice endDevice = AddEndDevice(nodeId: 5, securityKeysMask: KEY_S2_AUTHENTICATED);
            _applicationService.AddOrModifySecurity(_alias, SecurityVersions.S0 | SecurityVersions.S2, false, SECURE);
            _deviceManager.SetNodeInformation(endDevice, DeviceOptions.Listening, GENERIC_SWITCH_BINARY, 0x01, ALL, SECURE);

            _deviceManager.SetNodeInformationByKeys(endDevice, readOwnNode: true);

            Assert.IsEmpty(GetLastCommandClassLists()[2]);
        }

        private Controller AddController(byte nodeId)
        {
            _chip.NodeId = nodeId;
            Controller controller = _deviceManager.BasicApplicationLayer.CreateController();
            AddDevice(controller, Libraries.ControllerStaticLib);

            return controller;
        }

        private EndDevice AddEndDevice(byte nodeId, int securityKeysMask)
        {
            _chip.NodeId = nodeId;
            _chip.SecurityKeysMask = (byte)securityKeysMask;
            EndDevice endDevice = _deviceManager.BasicApplicationLayer.CreateEndDevice();
            endDevice.SerialApiCapability = 0x01;
            AddDevice(endDevice, Libraries.EndDeviceLib);

            return endDevice;
        }

        private void AddDevice(Device device, Libraries library)
        {
            device.Connect(new SerialPortDataSource("COM1"));
            device.Library = library;
            _deviceManager.Devices[_alias] = new DeviceHostClient(new DeviceHost()) { SClient = device, DeviceAlias = _alias };
            device.MemoryGetId();
        }

        /// <summary>
        /// Returns the key mask of the last request that set the requested keys. The request is command | sub command | length | mask.
        /// </summary>
        private byte GetLastRequestedKeysMask()
        {
            byte[] request = _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SECURITY_SETUP)
                .Last(x => x[1] == FakeSerialApiTransportLayer.SECURITY_SETUP_SET_REQUESTED_KEYS);

            return request[3];
        }

        /// <summary>
        /// Returns the three Command Class lists written last. Their request is command | length | list | length | list | length | list.
        /// </summary>
        private byte[][] GetLastCommandClassLists()
        {
            byte[] request = _chip.GetRequests(FakeSerialApiTransportLayer.CMD_APPL_NODE_INFORMATION_CMD_CLASSES).Last();
            var lists = new List<byte[]>();
            int index = 1;
            for (int i = 0; i < 3; i++)
            {
                lists.Add(request.Skip(index + 1).Take(request[index]).ToArray());
                index += 1 + request[index];
            }

            return lists.ToArray();
        }
    }
}
