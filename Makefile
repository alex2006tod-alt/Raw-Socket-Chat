PORT ?= 5000
UDP_PORT ?= 6000

.PHONY: tcp-server udp-server udp-client test-java test-udp clean

tcp-server:
	bash scripts/run-tcp-server.sh $(PORT)

udp-server:
	bash scripts/run-udp-server.sh $(UDP_PORT)

udp-client:
	mkdir -p udp-minimal/client/out
	javac -d udp-minimal/client/out udp-minimal/client/src/com/retele/udp/UdpClient.java
	java -cp udp-minimal/client/out com.retele.udp.UdpClient

test-java:
	mkdir -p tcp-chat-app/server/out
	javac -Xlint:all -Werror -d tcp-chat-app/server/out tcp-chat-app/server/src/com/retele/chat/*.java tcp-chat-app/server/test/com/retele/chat/*.java
	java -ea -cp tcp-chat-app/server/out com.retele.chat.ProtocolTest
	java -ea -cp tcp-chat-app/server/out com.retele.chat.PollTest
	java -ea -cp tcp-chat-app/server/out com.retele.chat.IntegrationTest

test-udp:
	bash scripts/test-udp-server.sh

clean:
	rm -rf tcp-chat-app/server/out udp-minimal/client/out
	$(MAKE) -C udp-minimal/server clean
