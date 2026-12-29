#define _POSIX_C_SOURCE 200809L

#include <arpa/inet.h>
#include <ctype.h>
#include <errno.h>
#include <netinet/in.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <time.h>
#include <unistd.h>

#define DEFAULT_PORT 6000
#define BUFFER_SIZE 1024

static volatile sig_atomic_t g_running = 1;

static void handle_signal(int sig) {
    (void)sig;
    g_running = 0;
}

static void format_timestamp(char *out, size_t size, const char *fmt) {
    time_t now = time(NULL);
    struct tm tm_buf;
    if (localtime_r(&now, &tm_buf) != NULL) {
        strftime(out, size, fmt, &tm_buf);
    } else {
        snprintf(out, size, "00:00:00");
    }
}

static void trim_trailing_newlines(char *str) {
    size_t len = strlen(str);
    while (len > 0 && (str[len - 1] == '\n' || str[len - 1] == '\r')) {
        str[--len] = '\0';
    }
}

static int starts_with_ci(const char *str, const char *prefix) {
    while (*prefix != '\0') {
        if (*str == '\0' || tolower((unsigned char)*str) != tolower((unsigned char)*prefix)) {
            return 0;
        }
        str++;
        prefix++;
    }
    return 1;
}

static void build_response(const char *request, char *response, size_t response_size) {
    /* Skip leading spaces */
    while (*request == ' ' || *request == '\t') {
        request++;
    }

    if (*request == '\0') {
        snprintf(response, response_size, "ERR Empty command. Try: PING, TIME, UPPER <text>, REVERSE <text>");
        return;
    }

    if (starts_with_ci(request, "PING") && (request[4] == '\0' || request[4] == ' ')) {
        snprintf(response, response_size, "PONG");
        return;
    }

    if (starts_with_ci(request, "TIME") && (request[4] == '\0' || request[4] == ' ')) {
        char ts[64];
        format_timestamp(ts, sizeof(ts), "%Y-%m-%d %H:%M:%S");
        snprintf(response, response_size, "TIME %s", ts);
        return;
    }

    if (starts_with_ci(request, "UPPER") && (request[5] == '\0' || request[5] == ' ')) {
        const char *arg = request + 5;
        while (*arg == ' ') {
            arg++;
        }
        if (*arg == '\0') {
            snprintf(response, response_size, "ERR Usage: UPPER <text>");
            return;
        }
        size_t i = 0;
        while (arg[i] != '\0' && i + 1 < response_size) {
            response[i] = (char)toupper((unsigned char)arg[i]);
            i++;
        }
        response[i] = '\0';
        return;
    }

    if (starts_with_ci(request, "REVERSE") && (request[7] == '\0' || request[7] == ' ')) {
        const char *arg = request + 7;
        while (*arg == ' ') {
            arg++;
        }
        if (*arg == '\0') {
            snprintf(response, response_size, "ERR Usage: REVERSE <text>");
            return;
        }
        size_t len = strlen(arg);
        if (len + 1 > response_size) {
            len = response_size - 1;
        }
        for (size_t i = 0; i < len; i++) {
            response[i] = arg[len - 1 - i];
        }
        response[len] = '\0';
        return;
    }

    if (starts_with_ci(request, "HELP") && (request[4] == '\0' || request[4] == ' ')) {
        snprintf(response, response_size, "Commands: PING | TIME | UPPER <text> | REVERSE <text>");
        return;
    }

    snprintf(response, response_size,
             "ERR Unknown command '%s'. Supported: PING, TIME, UPPER <text>, REVERSE <text>",
             request);
}

int main(int argc, char *argv[]) {
    int port = DEFAULT_PORT;
    if (argc >= 2) {
        char *endptr = NULL;
        long parsed = strtol(argv[1], &endptr, 10);
        if (endptr == argv[1] || *endptr != '\0' || parsed < 1 || parsed > 65535) {
            fprintf(stderr, "Usage: %s [port]\n", argv[0]);
            return EXIT_FAILURE;
        }
        port = (int)parsed;
    }

    struct sigaction sa;
    memset(&sa, 0, sizeof(sa));
    sa.sa_handler = handle_signal;
    sigemptyset(&sa.sa_mask);
    sa.sa_flags = 0; /* Do not set SA_RESTART so recvfrom unblocks on Ctrl+C */
    sigaction(SIGINT, &sa, NULL);
    sigaction(SIGTERM, &sa, NULL);

    int sockfd = socket(AF_INET, SOCK_DGRAM, 0);
    if (sockfd < 0) {
        perror("socket");
        return EXIT_FAILURE;
    }

    int opt = 1;
    setsockopt(sockfd, SOL_SOCKET, SO_REUSEADDR, &opt, sizeof(opt));

    struct sockaddr_in server_addr;
    memset(&server_addr, 0, sizeof(server_addr));
    server_addr.sin_family = AF_INET;
    server_addr.sin_addr.s_addr = htonl(INADDR_ANY); /* 0.0.0.0 */
    server_addr.sin_port = htons((uint16_t)port);

    if (bind(sockfd, (struct sockaddr *)&server_addr, sizeof(server_addr)) < 0) {
        perror("bind");
        close(sockfd);
        return EXIT_FAILURE;
    }

    printf("UDP Utility Server listening on 0.0.0.0:%d (single-threaded)\n", port);
    printf("Supported commands: PING, TIME, UPPER <text>, REVERSE <text>, HELP\n");
    printf("Press Ctrl+C to stop.\n\n");
    fflush(stdout);

    char recv_buf[BUFFER_SIZE];
    char send_buf[BUFFER_SIZE];
    char client_ip[INET_ADDRSTRLEN];
    char log_time[32];

    while (g_running) {
        struct sockaddr_in client_addr;
        socklen_t client_len = sizeof(client_addr);

        ssize_t n = recvfrom(sockfd, recv_buf, sizeof(recv_buf) - 1, 0,
                             (struct sockaddr *)&client_addr, &client_len);
        if (n < 0) {
            if (errno == EINTR && !g_running) {
                break;
            }
            perror("recvfrom");
            continue;
        }

        recv_buf[n] = '\0';
        trim_trailing_newlines(recv_buf);

        if (inet_ntop(AF_INET, &client_addr.sin_addr, client_ip, sizeof(client_ip)) == NULL) {
            snprintf(client_ip, sizeof(client_ip), "unknown");
        }
        uint16_t client_port = ntohs(client_addr.sin_port);
        format_timestamp(log_time, sizeof(log_time), "%H:%M:%S");

        printf("[%s] RECV %zd bytes from %s:%u -> \"%s\"\n",
               log_time, n, client_ip, client_port, recv_buf);

        build_response(recv_buf, send_buf, sizeof(send_buf));

        ssize_t sent = sendto(sockfd, send_buf, strlen(send_buf), 0,
                              (struct sockaddr *)&client_addr, client_len);
        if (sent < 0) {
            perror("sendto");
        } else {
            printf("[%s] SENT %zd bytes to   %s:%u <- \"%s\"\n",
                   log_time, sent, client_ip, client_port, send_buf);
        }
        fflush(stdout);
    }

    printf("\nShutting down UDP server.\n");
    close(sockfd);
    return EXIT_SUCCESS;
}
