import socket,sys
s=socket.create_connection(("127.0.0.1",int(sys.argv[3]) if len(sys.argv)>3 else 29410),timeout=float(sys.argv[2]) if len(sys.argv)>2 else 60)
f=s.makefile("rw",encoding="utf-8",newline="\n")
f.write(sys.argv[1]+"\n"); f.flush()
print(f.readline().rstrip("\n").replace(chr(1),"\n"))
