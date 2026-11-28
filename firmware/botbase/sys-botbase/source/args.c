#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* Reentrant tokenizer; preserves origargstr for echo and avoids strtok
 * interfering with the concurrent controller sequence thread. */
int parseArgs(char* origargstr, int (*callback)(int, char**))
{
    size_t n = strlen(origargstr);
    char* copy = malloc(n + 1);
    if (!copy) return -1;
    memcpy(copy, origargstr, n + 1);
    size_t capacity = n / 2 + 1;
    char** argv = malloc(capacity * sizeof(*argv));
    if (!argv) { free(copy); return -1; }
    int argc = 0;
    char* cursor = copy;
    while (*cursor)
    {
        cursor += strspn(cursor, " \r\n");
        if (!*cursor) break;
        argv[argc++] = cursor;
        cursor += strcspn(cursor, " \r\n");
        if (*cursor) *cursor++ = 0;
    }
    int ret = callback(argc, argv);
    free(argv);
    free(copy);
    return ret;
}
