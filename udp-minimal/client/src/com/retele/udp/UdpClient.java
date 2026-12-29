package com.retele.udp;

import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.Scanner;

/**
 * Interactive raw UDP client using java.net.DatagramSocket.
 * Measures round-trip time (RTT) and handles packet loss cleanly via a 3000ms socket timeout.
 */
public class UdpClient {
    private static final int DEFAULT_PORT = 6000;
    private static final int TIMEOUT_MS = 3000;
    private static final int BUFFER_SIZE = 2048;

    public static void main(String[] args) {
        System.out.println("=========================================");
        System.out.println("   Minimalist UDP Utility Client (Java)  ");
        System.out.println("=========================================");

        try (Scanner scanner = new Scanner(System.in, StandardCharsets.UTF_8)) {
            String host = args.length >= 1
                ? args[0].trim()
                : promptLine(scanner, "Enter WSL Ubuntu Server IP [127.0.0.1]: ", "127.0.0.1");

            int port = args.length >= 2
                ? parsePort(args[1])
                : parsePort(promptLine(scanner, "Enter Server UDP Port [" + DEFAULT_PORT + "]: ", String.valueOf(DEFAULT_PORT)));

            InetAddress serverAddress;
            try {
                serverAddress = InetAddress.getByName(host);
            } catch (IOException e) {
                System.err.println("Error: Could not resolve host '" + host + "': " + e.getMessage());
                return;
            }

            try (DatagramSocket socket = new DatagramSocket()) {
                socket.setSoTimeout(TIMEOUT_MS);

                System.out.println("\nTarget server : " + serverAddress.getHostAddress() + ":" + port);
                System.out.println("Socket timeout: " + TIMEOUT_MS + " ms");
                System.out.println("Commands      : PING | TIME | UPPER <text> | REVERSE <text> | HELP | QUIT\n");

                byte[] recvBuffer = new byte[BUFFER_SIZE];

                while (true) {
                    System.out.print("udp> ");
                    if (!scanner.hasNextLine()) {
                        break;
                    }
                    String command = scanner.nextLine().trim();
                    if (command.isEmpty()) {
                        continue;
                    }
                    if (command.equalsIgnoreCase("QUIT") || command.equalsIgnoreCase("EXIT")) {
                        System.out.println("Exiting UDP client.");
                        break;
                    }
                    sendAndPrintReply(socket, serverAddress, port, command, recvBuffer);
                }
            } catch (IOException e) {
                System.err.println("Failed to open DatagramSocket: " + e.getMessage());
            }
        }
    }

    private static String promptLine(Scanner scanner, String prompt, String defaultValue) {
        System.out.print(prompt);
        if (!scanner.hasNextLine()) {
            return defaultValue;
        }
        String input = scanner.nextLine().trim();
        return input.isEmpty() ? defaultValue : input;
    }

    private static void sendAndPrintReply(
        DatagramSocket socket,
        InetAddress serverAddress,
        int port,
        String command,
        byte[] recvBuffer
    ) {
        byte[] sendBytes = command.getBytes(StandardCharsets.UTF_8);
        DatagramPacket sendPacket = new DatagramPacket(sendBytes, sendBytes.length, serverAddress, port);
        DatagramPacket recvPacket = new DatagramPacket(recvBuffer, recvBuffer.length);

        long startNs = System.nanoTime();
        try {
            socket.send(sendPacket);
            socket.receive(recvPacket);
            double rttMs = (System.nanoTime() - startNs) / 1_000_000.0;

            String reply = new String(
                recvPacket.getData(),
                recvPacket.getOffset(),
                recvPacket.getLength(),
                StandardCharsets.UTF_8
            );
            String from = recvPacket.getAddress().getHostAddress() + ":" + recvPacket.getPort();
            System.out.printf("Reply from %s (RTT: %.2f ms): %s%n", from, rttMs, reply);
        } catch (SocketTimeoutException e) {
            System.out.printf(
                "[TIMEOUT] No response within %d ms (packet may have been lost or server unreachable at %s:%d).%n",
                TIMEOUT_MS, serverAddress.getHostAddress(), port
            );
        } catch (IOException e) {
            System.err.println("[IO ERROR] " + e.getMessage());
        }
    }

    private static int parsePort(String raw) {
        try {
            int p = Integer.parseInt(raw.trim());
            if (p >= 1 && p <= 65535) {
                return p;
            }
        } catch (NumberFormatException ignored) {
        }
        System.out.println("Invalid port '" + raw + "', falling back to " + DEFAULT_PORT + ".");
        return DEFAULT_PORT;
    }
}
