// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Zats.Services;
using ZWave.BasicApplication;
using ZWave.BasicApplication.Devices;
using ZWave.Enums;
using ZWave.Layers;
using Assert = NUnit.Framework.Assert;
using SecuritySchemes = ZWave.Enums.SecuritySchemes;

namespace ZatsServicesTests
{
    /// <summary>
    /// The Security Classes at which an End Device Serial API sends the commands that name none.
    /// </summary>
    [TestFixture]
    class DefaultSecurityTests
    {
        private const byte KEY_S2_UNAUTHENTICATED = 0x01;
        private const byte KEY_S2_AUTHENTICATED = 0x02;
        private const byte KEY_S0 = 0x80;

        private const byte SECURITY_SETUP_GET_SECURITY_KEYS = 0x00;

        private const byte RECEIVER_NODE_ID = 2;

        private readonly byte[] _basicSet = new COMMAND_CLASS_BASIC.BASIC_SET { value = 0xFF };

        private FakeSerialApiTransportLayer _chip;
        private DeviceManager _deviceManager;
        private Alias _alias;

        [SetUp]
        public void SetUp()
        {
            _chip = new FakeSerialApiTransportLayer();
            _deviceManager = new DeviceManager(true, null, null, null, null);
            _deviceManager.BasicApplicationLayer = new BasicApplicationLayer(_deviceManager.SessionLayer, new BasicFrameLayer(), _chip);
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
        public void GetDefaultSecuritySchemes_SetupWithoutSecurity_IsEmpty()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S0);

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.None);

            Assert.IsEmpty(_deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
            Assert.IsFalse(_deviceManager.UsesDefaultSecurity(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_SetupWithS0_IsS0Only()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED | KEY_S0);

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0);

            CollectionAssert.AreEqual(new[] { SecuritySchemes.S0 }, _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_SetupWithS2_HoldsTheS2KeysHighestFirst()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED | KEY_S0);

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S2);

            CollectionAssert.AreEqual(
                new[] { SecuritySchemes.S2_AUTHENTICATED, SecuritySchemes.S2_UNAUTHENTICATED },
                _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_SetupWithS0AndS2_HoldsEveryKeyOfTheChip()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S2_UNAUTHENTICATED | KEY_S0);

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);

            CollectionAssert.AreEqual(
                new[] { SecuritySchemes.S2_AUTHENTICATED, SecuritySchemes.S2_UNAUTHENTICATED, SecuritySchemes.S0 },
                _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_SetupWithS2OnAChipWithS0Only_IsEmpty()
        {
            EndDevice endDevice = AddEndDevice(KEY_S0);

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S2);

            Assert.IsEmpty(_deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
            Assert.IsTrue(_deviceManager.UsesDefaultSecurity(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_CalledTwice_ReadsTheKeysOnce()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            _chip.ClearRequests();

            _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice);
            _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice);

            Assert.AreEqual(1, GetKeyReadCount());
        }

        [Test]
        public void GetDefaultSecuritySchemes_AfterTheNifWasSetByKeys_ReadsTheKeysAgain()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice);
            _chip.SecurityKeysMask = KEY_S2_UNAUTHENTICATED;

            _deviceManager.SetNodeInformationByKeys(endDevice);

            CollectionAssert.AreEqual(new[] { SecuritySchemes.S2_UNAUTHENTICATED }, _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
        }

        [Test]
        public void GetDefaultSecuritySchemes_AfterALearnModeStarted_ReadsTheKeysAgain()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            _deviceManager.GetDefaultSecuritySchemes(_alias, endDevice);
            _chip.SecurityKeysMask = 0;

            _deviceManager.SetNodeInformationForLearnMode(_alias);

            Assert.IsEmpty(_deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
        }

        [Test]
        public void EnableDefaultSecurity_ChipWithoutTheSecuritySetupCommand_DoesNotEnable()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED);
            endDevice.Network.SupportedSerialApiCommands = new BitArray(256, true);
            endDevice.Network.SupportedSerialApiCommands[FakeSerialApiTransportLayer.CMD_SECURITY_SETUP] = false;
            _chip.ClearRequests();

            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);

            Assert.IsFalse(_deviceManager.UsesDefaultSecurity(_alias, endDevice));
            Assert.IsEmpty(_deviceManager.GetDefaultSecuritySchemes(_alias, endDevice));
            Assert.AreEqual(0, GetKeyReadCount());
        }

        [Test]
        public void SendData_WithoutCrc16Encapsulation_GoesOutAtTheHighestKey()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S0);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            var complianceService = new ComplianceService(_deviceManager);
            _chip.ClearRequests();

            complianceService.SendData(_alias, new Node(RECEIVER_NODE_ID), _basicSet);

            Assert.IsEmpty(_chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA));
            byte[] request = _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA_EX).Single();
            CollectionAssert.AreEqual(_basicSet, GetSentCommand(endDevice, request));
            // The request ends with Security Class | second transmit options | function ID.
            Assert.AreEqual((byte)SecuritySchemes.S2_AUTHENTICATED, request[request.Length - 3]);
        }

        [Test]
        public void SendData_WithCrc16Encapsulation_GoesOutWithoutSecurityClass()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S0);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            var complianceService = new ComplianceService(_deviceManager);
            complianceService.SendDataSettings.SetCRC16(_alias, true);
            _chip.ClearRequests();

            complianceService.SendData(_alias, new Node(RECEIVER_NODE_ID), _basicSet);

            Assert.IsEmpty(_chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA_EX));
            byte[] command = GetSentCommand(endDevice, _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA).Single());
            // CRC-16 Encapsulation Command Class | command | encapsulated command | checksum
            Assert.AreEqual(COMMAND_CLASS_CRC_16_ENCAP.ID, command[0]);
            CollectionAssert.AreEqual(_basicSet, command.Skip(2).Take(_basicSet.Length));
        }

        [Test]
        public void SendData_CommandsSupportedGetWithCrc16Encapsulation_IsSent()
        {
            EndDevice endDevice = AddEndDevice(KEY_S0);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            var complianceService = new ComplianceService(_deviceManager);
            byte[] commandsSupportedGet = new COMMAND_CLASS_SECURITY_2.SECURITY_2_COMMANDS_SUPPORTED_GET();

            complianceService.SendData(_alias, new Node(RECEIVER_NODE_ID), commandsSupportedGet);
            int sendCountWithoutKey = GetSendCount();
            complianceService.SendDataSettings.SetCRC16(_alias, true);
            complianceService.SendData(_alias, new Node(RECEIVER_NODE_ID), commandsSupportedGet);

            Assert.AreEqual(0, sendCountWithoutKey);
            Assert.IsEmpty(_chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA_EX));
            Assert.AreEqual(1, _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA).Length);
        }

        [Test]
        public void RequestData_WithCrc16Encapsulation_GoesOutWithoutSecurityClass()
        {
            EndDevice endDevice = AddEndDevice(KEY_S2_AUTHENTICATED | KEY_S0);
            _deviceManager.EnableDefaultSecurity(_alias, endDevice, SecurityVersions.S0 | SecurityVersions.S2);
            var complianceService = new ComplianceService(_deviceManager);
            complianceService.SendDataSettings.SetCRC16(_alias, true);
            _chip.ClearRequests();

            complianceService.RequestData(_alias, new Node(RECEIVER_NODE_ID), new COMMAND_CLASS_BASIC.BASIC_GET(),
                new COMMAND_CLASS_BASIC.BASIC_REPORT(), 100);

            Assert.IsEmpty(_chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA_EX));
            Assert.AreEqual(1, _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA).Length);
        }

        private EndDevice AddEndDevice(int securityKeysMask)
        {
            _chip.NodeId = 5;
            _chip.SecurityKeysMask = (byte)securityKeysMask;
            EndDevice endDevice = _deviceManager.BasicApplicationLayer.CreateEndDevice();
            endDevice.SerialApiCapability = 0x01;
            endDevice.Connect(new SerialPortDataSource("COM1"));
            endDevice.Library = Libraries.EndDeviceLib;
            // This manager of the session keeps the send settings of the device.
            endDevice.SessionClient.AddSubstituteManager(new SettingsSubstituteManager(endDevice.Network));
            _deviceManager.Devices[_alias] = new DeviceHostClient(new DeviceHost()) { SClient = endDevice, DeviceAlias = _alias };
            endDevice.MemoryGetId();

            return endDevice;
        }

        /// <summary>
        /// Returns the command a send request of the host carries. The request is command | NodeId | length | carried command | ...
        /// </summary>
        private static byte[] GetSentCommand(EndDevice endDevice, byte[] request)
        {
            int lengthIndex = endDevice.Network.IsNodeIdBaseTypeLR ? 3 : 2;

            return request.Skip(lengthIndex + 1).Take(request[lengthIndex]).ToArray();
        }

        /// <summary>
        /// Returns the number of send requests of the host, with and without a Security Class.
        /// </summary>
        private int GetSendCount()
        {
            return _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA).Length +
                _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SEND_DATA_EX).Length;
        }

        /// <summary>
        /// Returns the number of requests that read the keys of the chip. The request is command | sub command.
        /// </summary>
        private int GetKeyReadCount()
        {
            return _chip.GetRequests(FakeSerialApiTransportLayer.CMD_SECURITY_SETUP).Count(x => x[1] == SECURITY_SETUP_GET_SECURITY_KEYS);
        }
    }
}
