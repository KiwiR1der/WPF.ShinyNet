using System;

namespace WPF.ShinyNet
{
    public static class ModbusUtils
    {
        /// <summary>
        /// 后台生成 Modbus 报文的核心逻辑
        /// </summary>
        public static string GenerateMessage(string protocol, byte slaveId, byte funcCode, ushort address, ushort quantity)
        {
            byte[] payload = new byte[6];
            payload[0] = slaveId;
            payload[1] = funcCode;
            payload[2] = (byte)(address >> 8);
            payload[3] = (byte)(address & 0xFF);
            payload[4] = (byte)(quantity >> 8);
            payload[5] = (byte)(quantity & 0xFF);

            if (protocol == "Modbus-RTU")
            {
                byte[] crc = CalculateCrc16(payload);
                return BitConverter.ToString(payload).Replace("-", " ") + " " + BitConverter.ToString(crc).Replace("-", " ");
            }
            else if (protocol == "Modbus-ASCII")
            {
                string lrc = CalculateLrc(payload);
                string hexData = BitConverter.ToString(payload).Replace("-", "");
                return $":{hexData}{lrc}\r\n";
            }
            else // Modbus-TCP
            {
                // TCP 头部: 事务元标识(2) + 协议标识(2) + 长度(2)
                byte[] tcpHeader = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06 };
                return BitConverter.ToString(tcpHeader).Replace("-", " ") + " " + BitConverter.ToString(payload).Replace("-", " ");
            }
        }

        // CRC16 计算 (Modbus RTU)
        private static byte[] CalculateCrc16(byte[] data)
        {
            ushort crc = 0xFFFF;
            for (int i = 0; i < data.Length; i++)
            {
                crc ^= data[i];
                for (int j = 0; j < 8; j++)
                {
                    if ((crc & 1) != 0)
                    {
                        crc >>= 1;
                        crc ^= 0xA001;
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }
            }
            // 低位在前，高位在后
            return new byte[] { (byte)(crc & 0xFF), (byte)(crc >> 8) };
        }

        // LRC 计算 (Modbus ASCII)
        private static string CalculateLrc(byte[] data)
        {
            int sum = 0;
            foreach (byte b in data)
            {
                sum += b;
            }
            byte lrc = (byte)((~sum) + 1);
            return lrc.ToString("X2");
        }
    }
}
