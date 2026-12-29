CC = gcc
CFLAGS = -Wall -Wextra -Wpedantic -Werror -std=c11 -O2
TARGET = udp_server
SRC = udp_server.c

.PHONY: all clean run

all: $(TARGET)

$(TARGET): $(SRC)
	$(CC) $(CFLAGS) -o $(TARGET) $(SRC)

run: $(TARGET)
	./$(TARGET) 6000

clean:
	rm -f $(TARGET)
